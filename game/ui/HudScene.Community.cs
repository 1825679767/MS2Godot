using Godot;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The friend list: UICommunityDialog (0x4e4d, movie uicommunitydialog) and its query, UICommunityQueryDialog (0x4e4e, movie
/// uicommunityquerydialog: ask a friend, block, edit a memo), over CBuddyManager's entries. Live, the book is the session's (the
/// Buddy packets, 0x61) and the sends go out (Buddy 0x30, EventReward 0x97). Offline, an empty book, and the sends are logged.
/// Both C++ sides are kept between opens, as the client keeps its dialogs. The row popups (0x4e39) open by the tab
/// (OnBuddyPopupMenu: nearby, friends, home blocks) and the visit button asks, then moves (FUN_1418fde20).
/// </summary>
public partial class HudScene
{
    CommunityController community;          // UICommunityDialog's C++ side, kept between opens
    MovieDialog communityMovie;             // its movie, from open until OnEndClose
    CommunityQueryController communityQuery;
    MovieDialog communityQueryMovie;
    static BuddyBook offlineBuddies;
    BanTextChecker communityChecker;
    bool buddiesWatched;
    int? communityFieldId;                  // this scene's field id, read once
    Action unwatchBuddies;

    bool CommunityOpen => community != null && !community.IsClosed;
    bool CommunityQueryOpen => communityQuery != null && !communityQuery.IsClosed;

    /// <summary>CUIService::ToggleDialog(0x4e4d): open when closed, else vfunc_67.</summary>
    void ToggleCommunity()
    {
        if (!CommunityOpen) OpenCommunity();
        else community.Close();
    }

    /// <summary>UIMinimapDialog::vfunc_28 "OnMorePlayers" (uiminimapentity.cpp:1256-1263): when 0x4e4d is closed,
    /// SetTab(0) before toggling it open; when open, closes it.</summary>
    void ToggleCommunityFromMinimap()
    {
        if (!CommunityOpen)
        {
            community?.SetTab(0);
            OpenCommunity();
            community?.SetTab(0);
        }
        else community.Close();
    }

    /// <summary>OnReport (@0x1418fcee0, uicommon.cpp:310-328): plot owner report (CUserReportData type 4, kind 2) when
    /// standing on another player's plot -> CClientPlatformBase::vfunc_48 (ms2clientplatformbase.cpp:366-402) calls
    /// UIReportDialog::FUN_141ab9c50(owner, name, 0, 0) and opens UIReportDialog.</summary>
    bool ReportCurrentPlotOwner()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return false;
        long owner = live.CubeMap?.Owner ?? 0;
        if (!MinimapController.IsPlotReportable(owner, live.OwnAccountId)) return false;
        return OpenReportRealEstate(owner, live.CubeMap?.Name ?? "");
    }

    BuddyBook CommunityBook() => Ms2Godot.Net.LiveSession.Instance is { } live ? live.Buddies : (offlineBuddies ??= new BuddyBook());

    BanTextChecker CommunityChecker() => communityChecker ??= WindowTables.Checker(assets.Packs, assets.Language);

    /// <summary>
    /// The book's UI calls (CBuddyManager::OnBuddy): the notices (Unk_AkoMessage with bLog as a chat line), the chat lines,
    /// the message boxes, the sounds, protocol 18's rebuild (the query closes, the list runs BuildBuddyList(GetTab())), the
    /// game menu's friend count (FUN_141938ae0(0x4e4d, 0)), and the open dialogs' vfunc_79 after the book (CNetworkService
    /// runs the scene's OnBuddy before CUIService::FUN_141adbfb0). Subscribed once per scene.
    /// </summary>
    void WatchBuddies()
    {
        if (buddiesWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        buddiesWatched = true;
        var book = live.Buddies;
        book.Common = hudModel.Tables.Common;
        book.ShownName = name => hudModel.ShownName(name);
        void Notice(string text, int type, bool log)
        {
            if (string.IsNullOrEmpty(text) || SystemText == null) return;
            SystemText.ShowMessage(text, type, 0);
            if (log) ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
        }
        void Chat(string text, int kind) => ChatLog.AddSystemLine(text, kind);       // OnBuddy passes 12, TalkKind.Friend
        void Box(string text) => MessageBoxQueue.ShowMessageBox(text, 0, null, "");
        void Sound(string key) => FieldAudio.Instance?.PlayUi(key);
        void Rebuild()
        {
            if (CommunityQueryOpen) communityQuery.Close();
            if (CommunityOpen) community.BuildBuddyList(community.Tab);
        }
        void Count() => gameMenu?.UpdateNotifyCount(0x4e4d);
        void Packet(Ms2.Net.Packets.BuddyMessage m)
        {
            if (CommunityOpen) community.OnPacket(m);
            communityQuery?.OnPacket(m);                // closed too: a refusal that comes late still says so
            closingPhotoWindow?.OnBuddyPacket(m);       // UIDungeonClosingPhotoDialog::vfunc_79, an open dialog only
        }
        book.Notice += Notice;
        book.ChatLine += Chat;
        book.Box += Box;
        book.Sound += Sound;
        book.ListRebuild += Rebuild;
        book.MenuCount += Count;
        void Home(BuddyEventKind kind, long id, int n) => minimapSide?.OnBuddyEvent(kind, id, n);     // UIMinimapDialog's vfunc_buddy_3/4/5/10
        book.BuddyEvent += Home;
        live.BuddyPacket += Packet;
        // HomeBlockManager's notices (ShowSystemNotice(text, 1, 1)), the dispatcher's slot12..14 to the community dialog and
        // UICommunityQueryDialog::vfunc_79 on a HomeBlock packet.
        var blocks = live.HomeBlocks;
        blocks.Common = hudModel.Tables.Common;
        blocks.ShownName = name => hudModel.ShownName(name);
        void BlockNotice(string text) => SystemNoticeText(text);
        void BlockAdded(long id) { if (CommunityOpen) community.OnHomeBlockAdded(id); }
        void BlockMemo(long id) { if (CommunityOpen) community.OnHomeBlockMemo(id); }
        void BlockRemoved() { if (CommunityOpen) community.OnHomeBlockRemoved(); }
        void BlockPacket(Ms2.Net.Packets.HomeBlockPacket p) { if (CommunityQueryOpen) communityQuery.OnHomeBlockResult(p.Mode); }
        blocks.Notice += BlockNotice;
        blocks.Added += BlockAdded;
        blocks.MemoChanged += BlockMemo;
        blocks.Removed += BlockRemoved;
        live.HomeBlockPacketReceived += BlockPacket;
        // CBlockManager's texts: the AdminBlock notices (FUN_1412751b0(text, 0x14), a system chat line) and the block boxes
        var admin = live.Blocks;
        admin.Common = hudModel.Tables.Common;
        admin.CommonByKey = hudModel.Tables.Common;
        admin.Notice = text => { if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, TalkKind.SystemNotice); };
        admin.RegionKr = () => GameOptions.Current?.StatusOption?.RegionKr ?? false;
        admin.ShowHeldNotices();   // the login's account blocks
        unwatchBuddies = () =>
        {
            admin.Notice = null;
            blocks.Notice -= BlockNotice; blocks.Added -= BlockAdded; blocks.MemoChanged -= BlockMemo; blocks.Removed -= BlockRemoved;
            live.HomeBlockPacketReceived -= BlockPacket;
            book.Notice -= Notice; book.ChatLine -= Chat; book.Box -= Box; book.Sound -= Sound; book.ListRebuild -= Rebuild;
            book.MenuCount -= Count; book.BuddyEvent -= Home; live.BuddyPacket -= Packet;
            buddiesWatched = false;
        };
    }

    HomeBlockBook offlineHomeBlocks;
    /// <summary>TSingleton&lt;HomeBlockManager&gt;: the session's, or an empty one offline.</summary>
    HomeBlockBook HomeBlocks() => Ms2Godot.Net.LiveSession.Instance is { } live ? live.HomeBlocks : (offlineHomeBlocks ??= new HomeBlockBook());

    /// <summary>The friend dialogs' sends: out live, logged offline.</summary>
    void SendBuddy(Ms2.Net.Wire.IOutPacket packet)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } s) s.SendBuddy(packet);
        else GD.Print($"community: offline, not sent: {packet}");
    }

    /// <summary>BuildNearbyPlayerList's players (uibuddyeventlistener.cpp:1067): every player of the proxy map, the own one too.
    /// Offline, the HUD's player alone.</summary>
    IEnumerable<NearbyPlayer> NearbyPlayers()
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) return NearbyRows(live, NearbyRowOf);
        if (!hudModel.HasLocalPlayer) return Enumerable.Empty<NearbyPlayer>();
        var p = hudModel.Player;
        return new[] { new NearbyPlayer(0, p.Name ?? "", "", p.Level, p.SubJob, "", "", (0, 0, 0)) };
    }

    internal static IEnumerable<NearbyPlayer> NearbyRows(Ms2Godot.Net.LiveSession live,
        Func<Ms2Godot.Net.LiveSession, Ms2.Net.Packets.ProxyGameObj, NearbyPlayer> row) =>
        live.PlayerProxies.Where(p => p.CharacterId != 0).Select(p => row(live, p));

    /// <summary>One nearby row by character id (FindProxyObjectByOwner), null for none.</summary>
    NearbyPlayer FindNearby(long id)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return NearbyPlayers().FirstOrDefault(p => p.CharacterId == id);
        return live.PlayerProxy(id) is { } p ? NearbyRowOf(live, p) : null;
    }

    /// <summary>A proxy's row with its address, CProxyGameObject::FUN_1416c2600 (<see cref="AddressTable.ProxyAddress"/>): the own
    /// GetHomeAddress, a buddy's home from its buddy entry, another character's proxy home fields (m_b4 map, m_b8 plot, m_c0 home
    /// name).</summary>
    NearbyPlayer NearbyRowOf(Ms2Godot.Net.LiveSession live, Ms2.Net.Packets.ProxyGameObj p)
    {
        var maps = live.UgcMaps();
        string MapName(int id) => hudModel.Tables.MapName(id);
        return NearbyOf(live, p, p.CharacterId == live.CharacterId
            ? AddressTable.HomeAddress(live.Home, maps, MapName, ApartmentTexts)
            : AddressTable.ProxyAddress(false, "", live.Buddies.FindByAccount(p.CharacterId), p.HomePlotMapId, p.HomePlotNumber, p.HomeName ?? "", maps, MapName,
                p.HomeApartmentNumber, ApartmentTexts));
    }

    /// <summary>A player's proxy as FUN_1418d8540 reads it (uibuddyeventlistener.cpp:1327). GetTodayMemo (@0x1416c2570) gives the
    /// local player's own text for the own proxy.</summary>
    internal static NearbyPlayer NearbyOf(Ms2Godot.Net.LiveSession live, Ms2.Net.Packets.ProxyGameObj p, string address) =>
        new(p.CharacterId, p.Name ?? "", p.Picture ?? "", p.Level, p.Job, address,
            (p.CharacterId == live.CharacterId && live.Me.User is { } me ? me.Motto : p.Motto) ?? "",
            (p.AchievementCombat, p.AchievementAdventure, p.AchievementLifestyle));

    Action unwatchCommunity;

    /// <summary>The friend list as the entity events' listener (OnLoadComplete, uibuddyeventlistener.cpp:345): a player's proxy
    /// that comes, leaves or changes (vfunc_3 :883, vfunc_4 :904, vfunc_5 :923). A row is built only where the
    /// controller writes one: the moves of a full field, and every change on another tab, build none. The result ends the watch.</summary>
    internal static Action WatchNearby(Ms2Godot.Net.LiveSession live, CommunityController c,
        Func<Ms2Godot.Net.LiveSession, Ms2.Net.Packets.ProxyGameObj, NearbyPlayer> row)
    {
        bool replaced = false;   // the field's players went under the open window; the own proxy, no newcomer, brings its row back
        Action cleared = () => { replaced = true; c.OnNearbyReplaced(); };
        Action<Ms2.Net.Packets.ProxyGameObj> came = p =>
        {
            bool other = p.CharacterId != 0 && p.CharacterId != live.CharacterId;
            if (other) c.OnPlayerAdded(c.ShowsNearby ? row(live, p) : null, true);
            else if (replaced && p.CharacterId != 0) { replaced = false; c.OnNearbyReplaced(); }
        };
        Action<long> left = id => c.OnPlayerRemoved(id, id != 0 && id != live.CharacterId);
        Action<Ms2.Net.Packets.ProxyGameObj, int> changed = (p, flags) =>
        {
            if (c.ShowsPlayerUpdate(flags)) c.OnPlayerUpdated(row(live, p), flags);
        };
        live.PlayerProxyAdded += came;
        live.PlayerProxyRemoved += left;
        live.PlayerProxyChanged += changed;
        live.PlayerProxiesCleared += cleared;
        return () =>
        {
            live.PlayerProxyAdded -= came; live.PlayerProxyRemoved -= left; live.PlayerProxyChanged -= changed;
            live.PlayerProxiesCleared -= cleared;
        };
    }

    /// <summary>
    /// Opens the friend list (FUN_141924680 -> vfunc_65): the movie runs its own ActionScript with UICommunityDialog's C++ side
    /// (CommunityController). A dialog that is open is left; the movie is dropped when its close tween ends.
    /// </summary>
    void OpenCommunity()
    {
        if (GuideRefusesOpen("CommunityDialog")) return;
        if (CommunityOpen) return;
        if (communityMovie != null) { communityMovie.Host.Unload(); communityMovie.QueueFree(); communityMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var book = CommunityBook();
        book.Common = hudModel.Tables.Common;
        book.ShownName = name => hudModel.ShownName(name);
        if (community == null || community.Book != book)
        {
            var t = hudModel.Tables;
            var c = new CommunityController(book)
            {
                Common = t.Common,
                MapName = id => t.MapName(id) ?? "",
                Address = b => AddressTable.FormatChecked(Ms2Godot.Net.LiveSession.Instance?.UgcMaps(), id => t.MapName(id),
                    b.HomeMapId, b.HomePlot, b.HomeName, b.HomeApartment, ApartmentTexts),
                JobName = job => t.JobName(job),
                ProfileImagePath = (id, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(id, picture, true),
                SelfCharacterId = () => hudModel.HasLocalPlayer ? Ms2Godot.Net.LiveSession.Instance?.CharacterId : null,
                IsPartyMember = id => Ms2Godot.Net.LiveSession.Instance?.Party.Find(id) != null,
                FieldId = () => communityFieldId ??= FieldData.FindByXBlock(assets.Packs, xblock)?.Id ?? 0,   // GetFieldId
                NearbyPlayers = NearbyPlayers,
                FindNearby = FindNearby,
                Checker = CommunityChecker(),
                FeatureEnabled = hudModel.IsFeatureEnabled,
                Send = SendBuddy,
                HomeBlocks = HomeBlocks(),
            };
            c.QueryRequested += (a, b) => CommunityQuery().OnQuery(a, b);
            c.NoteRequested += (kind, name, id, character) => CommunityQuery().OnQuery(0, kind, name,
                id.ToString(System.Globalization.CultureInfo.InvariantCulture), character.ToString(System.Globalization.CultureInfo.InvariantCulture));
            c.WhisperRequested += name => { ChatLog?.Whisper(name); ClosePhoneCommunity(); };
            c.PopupRequested += (x, y, id, tab) =>                     // OnBuddyPopupMenu (uibuddyeventlistener.cpp:557)
            {
                var menu = EnsurePopupMenu();
                if (tab == 0) menu.OpenForNearby(x, y, id);
                else if (tab == 4) menu.OpenForHomeBlock(x, y, id);
                else menu.OpenForBuddy(x, y, id);
            };
            c.VisitState = BuildHomeVisitState;
            c.VisitNotice = msg => SystemText?.ShowMessage(msg, SystemTextController.Warning, 0);
            c.Visit = NewHomeVisitMove();
            c.VipPageRequested += () => WebBrowser.Navigate(Ms2.Ui.FeatureElements.Constants(assets.Packs).String("TencentWebURL", ""));   // the constant at +0x8838
            c.Unloaded += () => { communityMovie?.Host.Unload(); communityMovie?.QueueFree(); communityMovie = null; gameMenu?.OnDialogClosed(0x4e4d); };
            community = c;
            unwatchCommunity?.Invoke();
            unwatchCommunity = live == null ? null : WatchNearby(live, c, NearbyRowOf);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        communityMovie = NewCommunityMovie(community);
        GD.Print($"community: load={communityMovie.Loaded} in {sw.ElapsedMilliseconds} ms ({book.Count} entries)");
        uiRoot.AddChild(communityMovie);
        gameMenu?.OnDialogOpened(0x4e4d);
    }

    /// <summary>The GMS2 client's friend dialogs (no home blocks): the session's version, offline the data's.</summary>
    bool Gms2Community() => Ms2Godot.Net.LiveSession.Instance?.GameProfile.IsGms2 ?? hudModel.Tables.Locale == "NA";

    /// <summary>The query dialog's C++ side (made once; it opens itself through OpenRequested).</summary>
    CommunityQueryController CommunityQuery()
    {
        var book = CommunityBook();
        if (communityQuery != null && communityQuery.Book == book && communityQuery.HomeBlocks == HomeBlocks()) return communityQuery;
        var q = new CommunityQueryController(book)
        {
            Common = hudModel.Tables.Common,
            Checker = CommunityChecker(),
            SelfName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null,
            Send = SendBuddy,
            HomeBlocks = HomeBlocks(),
            IsGms2 = Gms2Community,
        };
        q.SystemNotice += text => SystemNoticeText(text);
        q.Sound += key => FieldAudio.Instance?.PlayUi(key);
        q.OpenRequested += OpenCommunityQuery;
        q.Unloaded += () => { communityQueryMovie?.Host.Unload(); communityQueryMovie?.QueueFree(); communityQueryMovie = null; };
        return communityQuery = q;
    }

    /// <summary>OpenDialog(0x4e4e) from the query's OnMessage: its movie with UICommunityQueryDialog's C++ side.</summary>
    void OpenCommunityQuery()
    {
        if (GuideRefusesOpen("CommunityQueryDialog")) return;
        if (CommunityQueryOpen) return;
        if (communityQueryMovie != null) { communityQueryMovie.Host.Unload(); communityQueryMovie.QueueFree(); communityQueryMovie = null; }
        communityQueryMovie = NewCommunityQueryMovie(communityQuery);
        GD.Print($"community: query load={communityQueryMovie.Loaded} (mode {communityQuery.Mode})");
        uiRoot.AddChild(communityQueryMovie);
    }

    /// <summary>vfunc_72 of the friend list each frame.</summary>
    void CommunityTick()
    {
        if (CommunityOpen) community.Process();
    }

    /// <summary>Enter answers the question for a name, or ends the note that is written; it would open the chat else.</summary>
    bool CommunityEnterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } k && !UiFocus.IsTyping && !AnyChatInputActive() && CommunityKeys(k);

    /// <summary>A letter typed at the open question while neither of its boxes has the keys (<see cref="CommunityQueryController.HoldsLetters"/>).</summary>
    bool CommunityLetterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, CtrlPressed: false, AltPressed: false, MetaPressed: false } k && (k.Unicode >= ' ' || k.Keycode is >= Key.Space and < Key.Special)
            && communityQuery is { HoldsLetters: true } && ViewShown(communityQueryMovie) && !UiFocus.IsTyping && !AnyChatInputActive() && !Ms2.Ui.InputBlock.TextFieldFocused();

    /// <summary>
    /// The friend dialogs' vfunc_13: UIDialog's first (Escape closes), then the query's Enter (onEnterKey) and Tab
    /// (onTabKey), and the list's Enter while a block memo is edited (endEditBanMemo). The query is modal, so it is asked first.
    /// </summary>
    bool CommunityKeys(InputEventKey k)
    {
        bool enter = k.Keycode is Key.Enter or Key.KpEnter;
        if (CommunityQueryOpen && ViewShown(communityQueryMovie))
        {
            if (communityQuery.OnKey(enter, k.Keycode == Key.Tab)) return true;
        }
        if (CommunityOpen && ViewShown(communityMovie))
        {
            if (enter && community.OnKey(true)) return true;
        }
        return false;
    }
}
