using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The in-field HUD over the field scene: top bar (uiupperhuddialog), minimap frame (uiminimapdialog), chat (uimessengerdialog),
/// HP/SP orb and quick slots (uimainplayerinfo), EXP bar (uiexpbar) and game menu (uigamemenudialog), built from the player's
/// own Gfx.m2d and fed from <see cref="StubHudData"/>.
/// Args after `--`: --hudshot DIR saves a shot after the field has loaded and quits; --field is passed to the field scene.
/// </summary>
public partial class HudScene : Node, IUiStageHost
{
    UiAssets assets;
    readonly StubHudData data = StubHudData.Instance;
    /// <summary>UIMessengerBrowser's windows (one per default messenger, LoadDefaultWindows) and UIGroupMessengerBrowser,
    /// run from their movies; built once and kept over a relayout, as the client keeps its dialogs.</summary>
    readonly List<(MovieDialog Movie, MessengerController Side)> messengers = new();
    /// <summary>
    /// UIMessengerBrowser's log, the lines all chat windows share. It lives in the game scene's UI, which a field move
    /// keeps, so it outlives this scene (made again per field); FUN_141275500 (unit_141274d10_uihelpers.cpp:327) clears it
    /// when the lobby is entered (CSceneStateMulti::OnEnter, scenestatemulti.cpp:345).
    /// </summary>
    public static readonly Ms2.Ui.Hud.MessengerBrowser ChatLog = new();
    /// <summary>UISceneGame::vfunc_48's s_bWelcomeShown (uiscenegame.cpp:192): the welcome line once per run.</summary>
    static bool welcomeShown;
    MovieDialog groupMessenger;
    uint noticeOpenTicks;               // NoticeDialogOpenSeconds
    readonly NewsNotificationRouter newsRouter = new();
    MovieDialog notice;                 // uinoticedialog (UINoticeDialog)
    /// <summary>FUN_1418dd0c0 + FUN_1418dd110 (uibuiltindialog.cpp): the two bottom bars' height, (DAT_1439f8ccc - 2) +
    /// (DAT_1439f8cd0 - 2) = 19 + 19 with feature 0xbd (the adventure level bar) on.</summary>
    const float ExpBarLift = 21 - 2, AdventureBarLift = 21 - 2;
    string shotDir; int frames;
    string frameCase;                       // --frametime closed|open|scroll: frame times over 300 frames instead of a shot
    readonly List<double> frameDelta = new(), frameProcess = new(), frameMovie = new(), frameTick = new();
    long callsAtStart, interpAtStart;
    float u;                                // the movies' draw scale (see UiScale)
    Player player; Control uiRoot;
    MovieDialog targetBar;                  // uiupperhpbar
    /// <summary>UIUpperHpBar's C++ side: the target HP bar at the top (Hit / Remove from combat, Process per frame).</summary>
    public Ms2.Ui.Hud.UpperHpBarController TargetBar { get; private set; }
    MovieDialog killCount;                  // uikillcount
    /// <summary>The kill counter (UIKillCount 0x4e51), kept across relayouts.</summary>
    public Ms2.Ui.Hud.KillCountController KillCount { get; private set; }
    /// <summary>The action key's tooltip (UIActionTooltip 0x4e5c); the field's action key poll refreshes it.</summary>
    public Ms2.Ui.Hud.ActionTooltipController ActionTooltip { get; private set; }
    MovieDialog actionTooltip;              // uiactiontooltip
    MovieDialog systemText;                 // uisystemtext
    /// <summary>UISystemText's C++ side: the system lines across the upper middle (the red warnings and the rest).</summary>
    public Ms2.Ui.Hud.SystemTextController SystemText { get; private set; }
    MovieDialog castingBar;                 // uicastingbar
    /// <summary>UICastingBar's C++ side: the cast gauge a caster starts (StartCasting) and is called back from.</summary>
    public Ms2.Ui.Hud.CastingBarController CastingBar { get; private set; }
    MovieDialog guideEvent;                 // uiguideevent
    CanvasLayer guideEventLayer;            // CommonDepth.GuideEvent (35): over the dialogs, under the tooltip and the cursor
    CanvasLayer cartoonOverModalLayer;      // CommonDepth.PopupModal (34): a story book over a modal box, under the guide
    readonly Ms2.Ui.KeptEffectHandle guideLoopEffect = new();   // UIGuideEvent's m_sound with the field effect service it is of
    /// <summary>The canvas layer of the guide movie: over the message box layer (<see cref="UiCanvasOrder.MessageBox"/>), under <see cref="TooltipLayer"/>.</summary>
    public const int GuideEventCanvasLayer = UiCanvasOrder.GuideEvent;
    /// <summary>UIGuideEvent's C++ side (0x4e53): the guide's tutorial balloon, summary panel, text tips and arrows.</summary>
    public Ms2.Ui.Hud.GuideEventController GuideEvent { get; private set; }
    DamageText damageText;
    PlayerHpBar playerBar;
    PlayerEpGauge epGauge;               // the own PC's UIEpProgress
    TombGaugeBar tombBar;
    DamageEffect damageEffect;              // UIDamageEffect, the low-HP screen effect
    int[] questShot;                        // --questlog TAB,SUBTAB[,QUEST]: the shot opens the quest log on these tabs, selecting the quest
    string questState;                      // --questlog-state LEVEL:ID,ID,..[:TRACKING]: the shot's quest state is these quests in progress at that level
    MovieDialog questLog;                   // UIQuestDialog, the quest log, run from its own movie while it is loaded
    Ms2.Ui.Hud.QuestDialogController questLogSide;   // its C++ side, kept while it is closed (m_180 / m_184 and the filters)
    int[][] windowShot;                     // --uigen-window FULL,W,H,FRAME[;...]: the options dialog's window requests (screen mode / resolution changes) at those frames
    int optionShot = -1;                    // --uigen-options PAGE: the shot opens the options dialog on that page, as the system menu does
    double optionScrollShot = -1;           // --uigen-option-scroll POS: then the page's scroll bar at POS (large = the bottom), as a drag does
    int optionCategoryShot = -1;            // --uigen-option-category N: then picks entry N of the open page's side list (an own entry has no page number)
    long partyMenuShot;                     // --uigen-party-menu ID: the party slot menu of that member
    string hoverShot;                       // --uigen-hover MOVIE:a.b.c (or MOVIE:@x,y): the pointer on that child of a hosted movie, or at that point (its tooltip shows)
    int msgboxShot = -1;                    // --uigen-msgbox KIND: 1 the exit box (Esc, Exit Game); with --uigen-options, 2 the reset box, 3 the unsaved changes box
    int worldMapShot = -1;                  // --worldmap STEP: the shot opens the world map (M); 1 searches "Henesys", 2 clicks the result; 3 and 4 close it (3 by the key, 4 by its close button) after hovering a tile and the air taxi icon, three open/hover/close cycles; 5 zooms it out by the wheel to its smallest scale, 6 halfway, 7 to the smallest then presses the locate button
    int sysmenuShot = -1;                   // --uigen-sysmenu STATE: the shot opens the system menu with Esc; 1 shows the channel combo, 2 opens its list
    string openShot;                        // --uigen-open inventory|dungeonroom|myinfo|levelupguide|gamedictionary[:tab:text]|achieve|chatscroll|meratmarket|famepoint|chapterbook:ID[:prologue]|changejob|randomcoupon: the shot opens that window, as I, P or Y does
    string guideShot;                       // --uigen-guide summary:TEXTID|tip:TEXTID|tutorial:TEXTID: the guide pane shows that text
    int arrowShot;                          // --uigen-arrow 170|200|60540|10740|210|10011|10012052: the shot points that table arrow (the rows' event ids)
    string dragShot;                        // --uigen-drag FROM>TO: both windows open, then a mouse drag from one slot binding to another (FROM "worn": the first worn equip slot)
    Vector2 dragFrom, dragTo;
    Ms2.Formats.World.DungeonRoomTable dungeonRooms => hudModel?.Tables?.DungeonRooms;     // the one room table (DungeonRoomTable::GetInstance), shared with the dungeon dialogs
    bool damageShot;                        // --damageshot: hits, exp, meso and a quest item's gain on the own player, then a
                                            // monster's critical, miss and block and the player's miss and block
    bool questFixture;                      // --questlog-fixture: the shot's quest log lists made-up quest state (QuestShotState)

    public override void _Ready()
    {
        UiAudio.Ensure(this);   // the UI sounds' players outlive the field (the flow's when it runs, else the HUD's own)
        WebBrowser.InClient = NavigateInClient;
        WebBrowser.InstallTestPages();
        // the page renderer, when set up: its node outlives the HUD (the renderer is the process's, as the service)
        if (WebHost.Install() is { } webHost) GetTree().Root.CallDeferred(Node.MethodName.AddChild, webHost);
        sinks.Own(v => WebHost.Off = v, () => WebHost.Off, CloseWebWindows);
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.HUDSHOT) shotDir = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.FRAMETIME) frameCase = args[i + 1];
        if (System.Array.IndexOf(args, Flag.ORACLE) >= 0) Ms2.Avm2.Interp.UseOracle = true;
        if (frameCase != null) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        RendererSettings.ApplyFrameLimit();
        PerfLog.ApplyFpsCap();
        // Unk_PCMove::IsActionKeyDown: the own pc's move, jump and walk keys (and the action key) are the ones this model's key table
        // binds, so the input-mode dialog's preset (arrows or W, A, S, D) moves it
        Ms2Godot.Movement.MoveInput.ActionKeyDown = moveActionKeyDown = TableActionDown;
        Ms2Godot.Movement.MoveInput.ActionKeyPressed = moveActionKeyPressed = TableActionPressed;
        ChatLog.BeginHost(this);
        ChatLog.ResetIdleTimer = () => Ms2.Net.WorldIdleTimer.Current?.ResetIdleTimer();   // UIMessenger::SendChat's end (uimessenger.cpp:4360): WorldService::ResetIdleTimer
        ChatLog.ToggleDynamicAction = ToggleDynamicAction;   // the messenger's eventEmotion
        ChatLog.ExecuteEmotion = ExecuteEmotionCommand;      // a typed line's emotion command
        // UIMessengerBrowser::vfunc_84's drops (uimessenger.cpp:2854, scenestategame.cpp:8385): a blinded name, a blocked
        // buddy, and a whisper refused by the account's whisper block option (uimessenger.cpp:2868)
        ChatLog.IsBlinded = name => GameOptions.Blind.IsBlocked(0, name);
        ChatLog.ChatPenalty = ChatPenalty;
        ChatLog.IsBlockedBuddy = (name, id) => CommunityBook() is { } buddies && (buddies.IsBlockedName(name) || (id != 0 && buddies.IsBlocked(id)));
        ChatLog.RefuseWhispers = () => GameOptions.AccountCommunity.DisableWhisperNotify;
        ChatLog.StreamerMode = static () => Settings.StreamerMode;
        Settings.StreamerModeChanged -= OnStreamerModeChanged;
        Settings.StreamerModeChanged += OnStreamerModeChanged;
        Settings.PadPromptStyleChanged -= OnPadPromptStyleChanged;
        Settings.PadPromptStyleChanged += OnPadPromptStyleChanged;
        SettingsBackupHost.LayoutImported -= ReloadLayoutAfterImport;
        SettingsBackupHost.LayoutImported += ReloadLayoutAfterImport;
        SettingsBackupHost.OptionHost = ImportOptionHost;
        StreamerModeBadge.Ensure(this);
        ChatLog.UserChatReceived += GameTts.SpeakChat;
        ChatLog.NameCalled += OnNameCalled;
        chatEmoticonFixture = args.Contains(Flag.CHATEMOTICON_FIXTURE);
        // FUN_14116d7a0's mask 2, CUIService::IsTextFieldFocused (@0x141adbb00, uiservice.cpp:1364): a field of the dialogs'
        // stage (main.gfx) takes typing, a Godot text control does, or a web page's editable node has the focus
        // (CWebBrowserService, webbrowserservice.cpp:219)
        sinks.Own(v => Ms2.Ui.InputBlock.TextFieldFocused = v, () => Ms2.Ui.InputBlock.TextFieldFocused,
            () => UiStage.TextFieldFocused || OffStageTextFocus.Focused || UiFocus.IsTyping || WebHost.Pages is { AnyEditing: true },
            static () => OffStageTextFocus.Focused || UiFocus.IsTyping || WebHost.Pages is { AnyEditing: true });
        questFixture = args.Contains(Flag.QUESTLOG_FIXTURE);
        damageShot = args.Contains(Flag.DAMAGESHOT);
        partyFixture = args.Contains(Flag.PARTY_FIXTURE);
        minimapPcsFixture = args.Contains(Flag.MINIMAP_PCS_FIXTURE);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.CHANNEL_LOAD_FIXTURE) channelLoadFixture = int.Parse(args[i + 1]);
        groupChatFixture = args.Contains(Flag.GROUPCHAT_FIXTURE);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.QUESTLOG) questShot = args[i + 1].Split(',').Select(int.Parse).ToArray();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.QUESTLOG_STATE) questState = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_SYSMENU) sysmenuShot = int.Parse(args[i + 1]);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_OPEN) openShot = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_GUIDE) guideShot = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_ARROW) arrowShot = int.Parse(args[i + 1]);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_DRAG) dragShot = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.WORLDMAP) worldMapShot = int.Parse(args[i + 1]);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_WINDOW) windowShot = Array.ConvertAll(args[i + 1].Split(';'), r => Array.ConvertAll(r.Split(','), int.Parse));
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.PAD_SHOT && int.TryParse(args[i + 1], out int shotPad))
        {
            GameOptionHost.ShotPadKind = shotPad;   // a shot has no pad: the kind its prompts read, with the pad option on
            GameOptions.GamePad.Use = true;
        }
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.PAD_SHOT_MODEL && Enum.TryParse(args[i + 1], true, out Ms2.Ui.PadModel shotModel)) Ms2Godot.Movement.PadPoll.ShotModel = shotModel;
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_OPTIONS) optionShot = int.Parse(args[i + 1]);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_OPTION_CATEGORY) optionCategoryShot = int.Parse(args[i + 1]);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_OPTION_SCROLL) optionScrollShot = double.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_MSGBOX) msgboxShot = int.Parse(args[i + 1]);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_HOVER) hoverShot = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UIGEN_PARTY_MENU) long.TryParse(args[i + 1], out partyMenuShot);
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.QUICKSLOTS) quickSlotShot = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.QUICKSLOTS_PLAYER) quickSlotPlayer = args[i + 1].Split(',').Select(int.Parse).ToArray();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.SHOP) shopShot = args[i + 1];
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.UI_FOLDER && args[i + 1].Split(',') is [var acct, var chr])
            CharacterFolder.Shot = new CharacterFolder(long.Parse(acct), long.Parse(chr));   // the dialogs' saved positions
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.SKILLBOOK) skillShot = args[i + 1].Split(',').Select(int.Parse).ToArray();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.SKILLCOMPACT) skillCompactShot = args[i + 1].Split(',').Select(int.Parse).ToArray();
        var dataDir = Settings.DataDir;
        if (string.IsNullOrEmpty(dataDir)) { GD.PushError("Set MS2_DATA (the client's Data folder), or fill in local.cfg."); GetTree().Quit(2); return; }
        assets = UiAssets.Shared(PackSet.Shared(dataDir));   // the field's pack set: its archives and its UI assets are shared with the session's other layers
        DataCache.BuildTablesOnce(assets.Packs);   // before the first table is read; nothing after a setup step or a start through the login
        PrepareBuffArt();
        PrepareTargetBarArt();
        PrepareKillCastArt();
        PrepareChatArt();
        PrepareGroupChatArt();
        PreparePhoneChatArt();
        PrepareMinimapArt();
        PrepareExpBarArt();
        PrepareMainBarArt();
        PreparePartyArt();
        PrepareQuestGuideArt();

        xblock = World.FieldContents.PendingXBlock ?? ArgField() ?? Field.StartField;   // as Field picks it; the field scene consumes the move
        xblockFieldId = XblockFieldId();
        worldMapTrail.Entered(xblockFieldId, null);
        ApplyPlayerScale();          // before the field's load builds its loading screen
        AddChild(fieldScene = GD.Load<PackedScene>("res://field.tscn").Instantiate());      // the field scene, untouched
        BuildHud();
        WatchParty();
        WatchPartySearch();
        WatchMapleSurvivalParty();
        WatchDungeonRoom();
        WatchPcInfo();
        WatchItemMerge();
        WatchItemRemake();
        WatchItemRemakeScroll();
        WatchItemSocketScroll();
        WatchItemSocketSystem();
        WatchItemRepackingScroll();
        WatchItemExchangeScroll();
        WatchItemExtractionScroll();
        WatchUnlimitedEnchant();
        WatchEnchantTransform();
        WatchMeratMarketErrors();
        // the portal and interact actions' notices & casting bar, the channel notices
        if (Ms2Godot.Net.LiveSession.Instance is { } livePortals)
        {
            livePortals.SystemNoticeSink = SystemNoticeText;
            livePortals.OwnClimbLearnt = OwnClimbLearnt;
            livePortals.SystemNoticeTypedSink = SystemNoticeText;
            livePortals.LackMeratAskSink = LackMeratAsk;
            livePortals.ChannelNoticeSink = ChannelNotice;
            livePortals.ChannelsChanged += ChannelsChanged;
            livePortals.ChannelLoadsChanged += ChannelLoadsChanged;
            livePortals.BalanceNumbersChanged += BalanceNumbersChanged;
            livePortals.GameToGameFailed += OnGameToGameFailed;
            livePortals.CastingBar = CastingBar;
            sinks.Own(v => livePortals.ItemRank = v, () => livePortals.ItemRank, (Func<int, int>)(id => hudModel?.Tables?.Items?.Get(id)?.Rank ?? 0));
            sinks.Own(v => livePortals.ItemExists = v, () => livePortals.ItemExists, (Func<int, bool>)(id => hudModel?.Tables?.Items is not { } items || items.Get(id) != null));
            sinks.Own(v => livePortals.CommonBoxSink = v, () => livePortals.CommonBoxSink, (Action<int>)(id => MessageBoxQueue.ShowCommon(id, 0, null, "")));
            livePortals.TaxiKey = TaxiKey;
            livePortals.InteractUiDialog = OpenInteractDialog;
            livePortals.InteractUiDialogClosed = InteractDialogClosed;
            livePortals.InteractUiDialogClose = CloseInteractDialog;
            livePortals.GuildPosterUpload = OpenGuildPosterUpload;
            livePortals.InteractFlagTooltipHide = HideGuildFlagTooltip;
            livePortals.InteractFlagTooltipShow = ShowGuildFlagTooltip;
            // CSceneStateGame::FUN_141736240 (@0x141736240, scenestategame.cpp:9340): ShowSystemNotice(strText, 0, 1) (type 0: chat copy only, no warning banner)
            sinks.Own(v => livePortals.TaskEventSink = v, () => livePortals.TaskEventSink, (Action<Ms2.Net.Packets.TaskEventMessage, string>)((m, title) => TaskEventNotices.Show(m, title, EnsureRewardNotify(), key => hudModel.Tables.Common(key), hudModel.Tables.ItemName, text => SystemNoticeText(text, 0, true))));
            sinks.Own(v => livePortals.ReactorRewardSink = v, () => livePortals.ReactorRewardSink, (Action<int, int>)((id, grade) => EnsureRewardNotify()?.ShowItemReward(id, grade)));
            sinks.Own(v => livePortals.PickupRewardSink = v, () => livePortals.PickupRewardSink, (Action<int, int, string, string>)((id, grade, name, icon) => EnsureRewardNotify()?.ShowPickedItem(id, grade, name, icon)));
            sinks.Own(v => livePortals.TalkRewardSink = v, () => livePortals.TalkRewardSink, (Action<int, int>)((id, grade) => EnsureRewardNotify()?.ShowPickedItem(id, grade)));
            sinks.Own(v => livePortals.TalkExpSink = v, () => livePortals.TalkExpSink, (Action<long>)(v => EnsureRewardNotify()?.ShowExp(v, 0)));
            sinks.Own(v => livePortals.TalkMesoSink = v, () => livePortals.TalkMesoSink, (Action<long>)(v => EnsureRewardNotify()?.ShowMoney(v, 0)));
            sinks.Own(v => livePortals.CashCouponSink = v, () => livePortals.CashCouponSink, (Action<int>)(id => EnsureRewardNotify()?.ShowCashCoupon(id)));
            sinks.Own(v => livePortals.GameMenuDirty = v, () => livePortals.GameMenuDirty, (Action)(() => gameMenu?.MarkDirty()));
            sinks.Own(v => livePortals.InventoryButtonsDirty = v, () => livePortals.InventoryButtonsDirty, (Action)(InventoryLevelButtons));
            sinks.Own(v => livePortals.QuickSlotGrayDirty = v, () => livePortals.QuickSlotGrayDirty, (Action)(() => playerInfo?.QueueSlotRefresh(Ms2.Ui.Hud.MainPlayerInfoController.RefreshGray)));
            sinks.Own(v => livePortals.PetItemSlotRefresh = v, () => livePortals.PetItemSlotRefresh, (Action<long>)(uid => inventory?.RefreshItemSlot(uid)));   // petmanager.cpp:807, :833: the 0x4e2d dialog when open
            sinks.Own(v => livePortals.PetInfoInit = v, () => livePortals.PetInfoInit, (Action<bool, bool, int>)((up, attack, auto) => gameMenu?.InitPetInfo(up, attack, auto)));   // :810, :836: the 0x4e28 dialog when open
            WatchReconnect(livePortals);
            Action<int, long> onFieldEnteredDiscord = (_, _) => UpdateDiscordPresence();
            livePortals.FieldEntered += onFieldEnteredDiscord;
            unwatchDiscordField = () => livePortals.FieldEntered -= onFieldEnteredDiscord;
        }
        UpdateDiscordPresence();
        sizeSource = GetViewport();
        sizeSource.SizeChanged += QueueRelayout;
    }

    Action restoreScale;

    /// <summary>The gate this HUD gives the cursor's idle hide (<see cref="MouseCursorLayer.SetPlaying"/>): a dialog, popup menu or
    /// message box is open (<see cref="GuidePopupOrBoxOpen"/>). Kept so the exit clears only its own.</summary>
    Func<bool> playGate;

    /// <summary>The live session's callbacks this scene set; given back in _ExitTree (the session outlives the scene).</summary>
    readonly OwnedSinks sinks = new();

    /// <summary>
    /// The field draws to the whole window, as the client's back buffer is the window's client area and every movie's
    /// viewport is that render target (GFxMovie::vfunc_6 / vfunc_7). So the project's 1280 x 720 canvas stretch (which
    /// letterboxes) is off while this scene runs, and the HUD lays itself out for the window instead (BuildHud).
    /// </summary>
    public override void _EnterTree()
    {
        GateFrameClock();
        playGate = GuidePopupOrBoxOpen;
        MouseCursorLayer.SetPlaying(playGate);     // the cursor's idle hide runs while a field is played
#if MS2_TESTHOOKS
        Tests.GpuCensus.Init();     // MS2_CENSUS only (tools/perfgate/census.sh)
        // --full-window WxH: a full window of w x h, as the options file's full window would make it through the setup screen
        // (this scene started on its own keeps the window it was launched with); for shots and perf runs at a screen's size
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == Flag.FULL_WINDOW && args[i + 1].Split('x') is [var fw, var fh] && int.TryParse(fw, out int w) && int.TryParse(fh, out int h))
                ScreenMode.ApplyRequest(new Ms2.Formats.Options.WindowRequest(false, true, w, h));
#endif
        restoreScale = ScreenMode.UseWindowPixels(GetWindow());
        MovieDialog.SceneResizer = this;    // the HUD resizes every movie, the message box, tooltip and cursor layers' too
        ScreenMode.AdoptWindow();       // started on its own: the options dialog shows this window (ScreenModes.Adopt)
        Ms2Godot.Net.ProfileImageService.Images.Ready += ProfileImageReady;
        Ms2Godot.Net.ProfileImageService.ProductIcons.Ready += UgcItemIconReady;
    }

    /// <summary>Feature 0xb5 (the game pad feature) from the data packs.</summary>
    bool PadFeature() => Ms2.Ui.LobbyFeatures.IsEnabledByName(assets.Packs, Ms2.Ui.FeatureTable.Names[0xb5 - 1]);

    /// <summary>The pad kind the key table's default loads follow (OnKeyTable mode 0, keytable.cpp:296-319): null with feature 0xb5 off.</summary>
    Func<int> PadDefaultsKind() => PadFeature() ? () => GameOptionHost.DetectPadKind(true) : null;

    /// <summary>MS2InputService::SetGamePadEnabled (ms2inputservice.cpp:604-614): no pad found after DetectGamePad shows the type 1 box
    /// "s_gamepad_notice_search_gamepad". Its callback (@0x140d8c8d0) only re-enumerates the devices on OK, which Godot does by itself.</summary>
    void OnGamepadSearchNotice()
    {
        if (GameOptionHost.DetectPadKind(PadFeature()) != 0 || commonStrings == null) return;
        Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(commonStrings("s_gamepad_notice_search_gamepad"), 1, null, "");
    }

    /// <summary>UISceneGamePlay::vfunc_11 (@0x141aca1a0, uiscenegame.cpp:1091): the game scene re-applies the character file's pad
    /// switch (SetGamepadEnabled(state.Use, notify off)). With the pad on and no pad key in the table (a saved table without pad
    /// rows), the pad file loads (MS2InputService::SetGamePadEnabled, ms2inputservice.cpp:615-621); the player info and the upper
    /// HUD take the switch when they are built.</summary>
    void EnterScenePad()
    {
        if (ScenePadKind() is { } kind) hudModel?.Keys?.LoadDefaultPadKeysIfUnset(kind());
    }

    /// <summary>The pad kind the game scene checks the pad rows against (<see cref="EnterScenePad"/>), null while the pad is not read
    /// (<see cref="Ms2Godot.Movement.PadPoll.Enabled"/>: the pad option, or the --gamepad switch, which reads the pad as the option does).</summary>
    Func<int> ScenePadKind() => Ms2Godot.Movement.PadPoll.Enabled ? () => GameOptionHost.DetectPadKind(PadFeature()) : null;

    /// <summary>A pad joining or leaving with the pad on: the kind can change (DetectGamePad runs on every device change), so the pad
    /// rows are checked against it again (<see cref="Ms2.Ui.KeyTable.LoadDefaultPadKeysIfUnset"/>: a PlayStation pad plugged in after
    /// login with the Xbox file's rows still unchanged takes the PlayStation file).</summary>
    bool joyConnectionHooked;

    void OnJoyConnection(long device, bool connected)
    {
        if (connected) FrontEndPadLayer.Ensure(this);
        if (Ms2Godot.Movement.PadPoll.Enabled) hudModel?.Keys?.LoadDefaultPadKeysIfUnset(GameOptionHost.DetectPadKind(PadFeature()));
    }

    /// <summary>SetGamepadEnabled's HUD calls: MainPlayerInfo ChangeSkillSlot, then UpperHud SetGamePadMode.</summary>
    void OnGamepadEnabled(bool use)
    {
        // MS2InputService::SetGamePadEnabled runs first (@0x140d8b900): with the pad on and no pad key set, the pad file loads
        if (use)
        {
            FrontEndPadLayer.Ensure(this);
            hudModel?.Keys?.LoadDefaultPadKeysIfUnset(GameOptionHost.DetectPadKind(PadFeature()));
        }
        playerInfo?.SetGamePadMode(use);
        upperHudSide?.SetGamePadMode(use);
    }

    /// <summary>The pad prompt style changed: the quick slot bar redraws its pad key captions (the other prompts read the style when they are shown).</summary>
    void OnPadPromptStyleChanged() => playerInfo?.SetGamePadMode(GameOptions.GamePad.Use);

    void OnStreamerModeChanged(bool on)
    {
        ChatLog.RefreshStreamerMode();
        Ms2Godot.Net.LiveSession.Instance?.Mails.ResolveAgain();   // before the mail list draws them
        offlineMails?.ResolveAgain();
        if (whisperNotifyMovie != null && IsInstanceValid(whisperNotifyMovie)) whisperNotifyMovie.Visible = !on;
        for (int i = 0; i < MovieDialog.Live.Count; i++) MovieDialog.Live[i].OnStreamerModeChanged();
    }

    /// <summary>
    /// Leaving the tree: the size handler is dropped first, because restoring the window's content scale mode emits the root
    /// viewport's size_changed at once, while this scene and its field are already on their way out.
    /// </summary>
    public override void _ExitTree()
    {
        MouseCursorLayer.ClearPlaying(playGate);
        EndMinimapPins();
        Settings.PadPromptStyleChanged -= OnPadPromptStyleChanged;
        Settings.StreamerModeChanged -= OnStreamerModeChanged;
        SettingsBackupHost.LayoutImported -= ReloadLayoutAfterImport;
        WatchPhoneMenuBoxes(false);
        if (SettingsBackupHost.OptionHost == ImportOptionHost) SettingsBackupHost.OptionHost = null;
        GameOptions.GamepadEnabledChanged -= OnGamepadEnabled;
        GameOptions.GamepadSearchNotice -= OnGamepadSearchNotice;
        if (joyConnectionHooked) { Input.JoyConnectionChanged -= OnJoyConnection; joyConnectionHooked = false; }
        if (WebBrowser.InClient == (System.Action<string>)NavigateInClient) WebBrowser.InClient = null;
        // the dialogs go with the scene without their hide (UiHost.Unload fires no Unloaded): the layers they hold are given
        // back here, or the next login starts with the action keys off and the next modal leaves the own pc frozen
        KeyInput.ReleaseAll();
        keySides.Clear();
        ClearWheelKey();
        Ms2Godot.Movement.MoveInput.WindowFocused = true;
        ClearHeldActionKeys();
        keyFishingHeld = false;
        if (Ms2Godot.Movement.MoveInput.ActionKeyDown == moveActionKeyDown) Ms2Godot.Movement.MoveInput.ActionKeyDown = null;
        if (hudModel != null && KeyTable.Game == hudModel.Keys) KeyTable.Game = null;
        if (Ms2Godot.Movement.MoveInput.ActionKeyPressed == moveActionKeyPressed) Ms2Godot.Movement.MoveInput.ActionKeyPressed = null;
        ExitTouch();                     // the touch controls' held keys, stick and mouse emulation
        ExitPad();                       // the pad cursor's lock and a held pad click outlive the scene otherwise
        ResetSceneHotkeys();
        // the same for the mini game sub scene (0x6200022) Mapleopoly or card reverse holds while open
        blueMarble?.LeaveSceneAtHudExit();
        cardReverse?.LeaveSceneAtHudExit();
        questGuideSide?.SavePageIndex(persist: false);   // UIQuestGuideDialog::vfunc_67 (@0x141aa9cb0): persist tracker page per character; UnwatchSessionLeftovers owns SaveTransform
        inventory = null;
        itemUseInventory = null;
        CleanupAdPush();
        UnhookCubePalette();             // the build palette's movie goes with the scene; the session's hooks into it go here
        // the same for the world map's tile reads: a map still open here has no close to drop the ones no frame took, and the
        // read-ahead store is the pack set's (shared by every scene), so they would stay held
        if (worldMapTileReads != null) { assets.DropPrefetched(worldMapTileReads); worldMapTileReads = null; }
        if (Ms2Godot.Net.LiveSession.Instance is { } livePortals)
        {
            if (livePortals.SystemNoticeSink == (Action<string>)SystemNoticeText) livePortals.SystemNoticeSink = null;
            if (livePortals.OwnClimbLearnt == (Func<bool>)OwnClimbLearnt) livePortals.OwnClimbLearnt = null;
            if (livePortals.SystemNoticeTypedSink == (Action<string, int>)SystemNoticeText) livePortals.SystemNoticeTypedSink = null;
            if (livePortals.LackMeratAskSink == (Action)LackMeratAsk) livePortals.LackMeratAskSink = null;
            if (livePortals.CastingBar == CastingBar) livePortals.CastingBar = null;
            if (livePortals.TaxiKey == (Action)TaxiKey) livePortals.TaxiKey = null;
            livePortals.CashCallFeature = null; livePortals.CashCallMerats = null;   // the exited scene's model stays out of the next scene's call
            if (livePortals.InteractUiDialog == (Func<string, string, int>)OpenInteractDialog)
            {
                livePortals.InteractUiDialog = null;
                livePortals.InteractUiDialogClosed = null;
                livePortals.InteractUiDialogClose = null;
            }
            if (livePortals.GuildPosterUpload == (Action<string, int>)OpenGuildPosterUpload) livePortals.GuildPosterUpload = null;
            if (livePortals.InteractFlagTooltipHide == (Action)HideGuildFlagTooltip)
            {
                livePortals.InteractFlagTooltipHide = null;
                livePortals.InteractFlagTooltipShow = null;
            }
        }
        sinks.ReleaseAll();
        ClearWiredBreakManager();
        unwatchWedding2?.Invoke();     // the manager's results outlive this scene
        unwatchWedding2 = null;
        unwatchDamage?.Invoke();
        unwatchDamage = null;
        UnwatchPvp();
        UnwatchMapleSurvival();
        UnwatchPvpTeam();
        UnwatchPvpGuildTeam();
        UnwatchStateObserver();
        UnwatchSeamlessChannel();
        UnwatchHideAndSeek();
        UnwatchWorldChampion();
        UnwatchQuiz();
        UnwatchMicrogame();
        UnwatchSurvey();
        unwatchMinimapPing?.Invoke();
        unwatchMinimapPing = null;
        unwatchMinimapTriggers?.Invoke();
        unwatchMinimapTriggers = null;
        UnwatchQuestEvents();
        UnwatchQuestDispatch();
        MassiveEventUnwatch();
        TriggerTimerUnwatch();
        TypingGameUnwatch();
        PvpObserverUnwatch();
        RoomTimerUnwatch();
        EventFieldUnwatch();
        SidePopupUnwatch();
        unwatchWorldMap?.Invoke();
        unwatchWorldMap = null;
        NpcDuelHpBarUnwatch();
        CloseQuestNavigation();
        unwatchQuestGuide?.Invoke();
        unwatchQuestGuide = null;
        unwatchMinimapPcs?.Invoke();
        unwatchMinimapPcs = null;
        unwatchFieldPopup?.Invoke();
        unwatchFieldPopup = null;
        unwatchCommunity?.Invoke();
        unwatchCommunity = null;
        UnwatchObserving();
        unwatchMinimapNpcs?.Invoke();
        unwatchMinimapNpcs = null;
        unwatchMinimapPortals?.Invoke();
        unwatchMinimapPortals = null;
        if (Ms2Godot.Net.LiveSession.Instance is { } liveChannel) { liveChannel.ChannelsChanged -= ChannelsChanged; liveChannel.ChannelLoadsChanged -= ChannelLoadsChanged; liveChannel.BalanceNumbersChanged -= BalanceNumbersChanged; liveChannel.GameToGameFailed -= OnGameToGameFailed; if (liveChannel.ChannelNoticeSink == (Action<int, int>)ChannelNotice) liveChannel.ChannelNoticeSink = null; }
        UnwatchReconnect();
        RevivalUnwatch();
        UnwatchDungeonReviveCounter();
        unwatchQuickSlotState?.Invoke();
        unwatchBuffs?.Invoke();
        unwatchQuickSlotState = null;
        unwatchParty?.Invoke();
        unwatchParty = null;
        unwatchPartySearch?.Invoke();
        unwatchPartySearch = null;
        unwatchPartyDps?.Invoke();
        unwatchPartyDps = null;
        unwatchChaosDps?.Invoke();
        unwatchChaosDps = null;
        unwatchDungeonRoom?.Invoke();
        unwatchDungeonRoom = null;
        unwatchDungeonControlCenter?.Invoke();
        unwatchDungeonControlCenter = null;
        unwatchAchieves?.Invoke();
        unwatchAchieves = null;
        unwatchFame?.Invoke();
        unwatchFame = null;
        unwatchDailyMission?.Invoke();
        unwatchDailyMission = null;
        unwatchMentoring?.Invoke();
        unwatchMentoring = null;
        unwatchCartoonBook?.Invoke();
        unwatchCartoonBook = null;
        unwatchWedding?.Invoke();
        unwatchWedding = null;
        unwatchMails?.Invoke();
        unwatchMails = null;
        unwatchTrades?.Invoke();
        unwatchTrades = null;
        unwatchBlackMarket?.Invoke();
        unwatchBlackMarket = null;
        unwatchShop?.Invoke();
        unwatchShop = null;
        UnwatchMeratMarketErrors();
        unbindMeratQueue?.Invoke();
        unbindMeratQueue = null;
        unwatchBeauty?.Invoke();
        unwatchFittingDoll?.Invoke();
        UnwatchTriggerEditor();
        unwatchPcInfo?.Invoke();
        unwatchPcInfo = null;
        unwatchBuddies?.Invoke();
        unwatchBuddies = null;
        unwatchGuild?.Invoke();
        unwatchGuild = null;
        unwatchClubs?.Invoke();
        unwatchClubs = null;
        unwatchGemErrors?.Invoke();
        unwatchGemErrors = null;
        CastingBar?.Hide();                 // leaving the game scene (FUN_141adad20, uiservice.cpp:884): vfunc_3
        StanceBar?.Hide();                  // (uiservice.cpp:898): UIStanceBar::vfunc_3
        KillCount?.Reset();                 // UIKillCount::vfunc_3 (@0x1419df1f0): nothing shown
        GuideEvent?.Hide();                 // UIGuideEvent::vfunc_3 (:877): the tips are dropped with the scene
        unwatchDiscordField?.Invoke();
        unwatchDiscordField = null;
        unwatchAutoActionSale?.Invoke();
        unwatchAutoActionSale = null;
        if (Ms2Godot.Net.LiveSession.Instance is { } liveSession) { liveSession.GuidePane = null; liveSession.FindDialogOf = null; liveSession.OpenDialogById = null; liveSession.StateSkillPet = null; liveSession.OpenDialogByName = null; liveSession.SetVisibleUiOf -= ApplySetVisibleUi; liveSession.DungeonRoomOf = null; liveSession.LimitAchieveName = null; liveSession.LimitEffectName = null; liveSession.DungeonRecords.Rooms = null;
            liveSession.GuideKeysOf = null; liveSession.GuideKeyDownOf = null; if (liveSession.GuideHud == this) liveSession.GuideHud = null; if (liveSession.TargetBar == TargetBar) liveSession.TargetBar = null; if (liveSession.StanceBar == StanceBar) liveSession.StanceBar = null; if (liveSession.KillCount == KillCount) liveSession.KillCount = null; }
        unwatchNotices?.Invoke();
        unwatchNotices = null;
        if (liveHome != null) { liveHome.HomeOptions = null; liveHome.HomeInfoApplied -= OnHomeInfoApplied; liveHome.SaveSlotsUpdated -= OnSaveSlotsUpdated; UnbindCubeBill(liveHome); UnbindHomeInfo(); UnbindRealEstate(); liveHome = null; }
        unwatchChat?.Invoke();
        unwatchChat = null;
        ChatLog.FileLogger?.Dispose();
        ChatLog.FileLogger = null;
        Settings.ChatOptionsChanged -= ApplyChatOptions;
        Settings.CombatOptionsChanged -= ApplyCombatOptions;
        Settings.MinimapOptionsChanged -= ApplyMinimapOptions;
        MovieLayerHost.Layers.Changed -= OnMinimapLayerChanged;
        Settings.WorldMapZoomGlideChanged -= ApplyWorldMapZoomGlide;
        Settings.MenuButtonLabelsChanged -= ApplyMenuButtonLabels;
        MovieLayerHost.Layers.Changed -= OnWorldMapLayerChanged;
        Ms2.Ui.FieldMoveCover.Raised -= OnFieldMoveCoverRaised;
        unwatchCommunityPopup?.Invoke();
        unwatchCommunityPopup = null;
        unwatchNewItems?.Invoke();
        unwatchNewItems = null;
        unwatchHighlightMenu?.Invoke();
        unwatchHighlightMenu = null;
        unwatchLearningQuest?.Invoke();
        unwatchLearningQuest = null;
        unwatchEventWidgets?.Invoke();
        unwatchEventWidgets = null;
        unwatchBurning?.Invoke();
        unwatchBurning = null;
        unwatchItemMerge?.Invoke();
        unwatchItemMerge = null;
        UnwatchPhotoMode();
        if (hudModel?.Keys != null) hudModel.Keys.LocalKeysSaved -= Settings.SavePhotoModeKeys;
        unwatchPhotoStudio?.Invoke();
        unwatchPhotoStudio = null;
        unwatchItemRemake?.Invoke();
        unwatchItemRemake = null;
        unwatchItemSocketSystem?.Invoke();
        unwatchItemSocketSystem = null;
        unwatchItemRemakeScroll?.Invoke();
        unwatchItemRemakeScroll = null;
        unwatchItemSocketScroll?.Invoke();
        unwatchItemSocketScroll = null;
        unwatchItemRepackingScroll?.Invoke();
        unwatchItemRepackingScroll = null;
        unwatchItemExchangeScroll?.Invoke();
        unwatchItemExchangeScroll = null;
        unwatchItemExtractionScroll?.Invoke();
        unwatchItemExtractionScroll = null;
        unwatchUnlimitedEnchant?.Invoke();
        unwatchUnlimitedEnchant = null;
        unwatchEnchantTransform?.Invoke();
        unwatchEnchantTransform = null;
        UnloadEnchantSelect();
        UnloadUpgradeWindows();
        UnloadItemOptionCreate();
        unwatchPrestige?.Invoke();
        unwatchPrestige = null;
        unwatchCouple?.Invoke();
        unwatchCouple = null;
        unwatchCharacterAbility?.Invoke();
        unwatchCharacterAbility = null;
        unwatchChangeJob?.Invoke();
        unwatchQuestPostBox?.Invoke();
        unwatchQuestPostBox = null;
        unwatchGameMenuPopups?.Invoke();
        unwatchGameMenuPopups = null;
        unwatchChangeJob = null;
        unwatchFishingBook?.Invoke();
        unwatchFishingBook = null;
        fieldRewards?.Unwatch();
        unwatchMeso?.Invoke();
        unwatchMeso = null;
        unwatchGlobalPortal?.Invoke();
        unwatchGlobalPortal = null;
        unwatchRecallScroll?.Invoke();
        unwatchRecallScroll = null;
        unwatchWhisperNotify?.Invoke();
        unwatchWhisperNotify = null;
        unwatchSystemMail?.Invoke();
        unwatchSystemMail = null;
        unwatchDtAttend?.Invoke();
        unwatchDtEvent?.Invoke();
        unwatchSnowman?.Invoke();
        unwatchStarShop?.Invoke();
        unwatchRps?.Invoke();
        unwatchGallery?.Invoke();
        unwatchCollectItemGroup?.Invoke();
        unwatchBingo?.Invoke();
        unwatchStampEvent?.Invoke();
        unwatchCashAttend?.Invoke();
        unwatchVip?.Invoke();
        unwatchPcBang?.Invoke();
        unwatchGameNotices?.Invoke();
        unwatchCashShop?.Invoke();
        unwatchSmartRecommend?.Invoke();
        unwatchLongTermAttend?.Invoke();
        unwatchTimeRun?.Invoke();
        ClosePaybackAtLeave();
        unwatchTaxiFound?.Invoke();
        unwatchTaxiFound = null;
        foreach (var (_, c) in messengers) ChatLog.Windows.Remove(c);
        ChatLog.UserChatReceived -= GameTts.SpeakChat;
        ChatLog.NameCalled -= OnNameCalled;
        if (SystemText != null) SystemText.MessageShown -= GameTts.SpeakNotice;
        GameTts.Stop();
        ChatLog.WindowCreated -= OnMessengerCreated;
        ChatLog.WindowClosed -= OnMessengerClosed;
        UnhookChatEmoticon();
        if (groupBrowser != null) groupBrowser.Book.Messenger = () => null;     // a live session's book outlives this scene
        unwatchLivePlayer?.Invoke();
        unwatchLivePlayer = null;
        unbindBoxAnswers?.Invoke();
        unbindBoxAnswers = null;
        UnwatchSessionLeftovers();
        UnwatchGameRanking();
        Ms2Godot.Net.ProfileImageService.Images.Ready -= ProfileImageReady;
        Ms2Godot.Net.ProfileImageService.ProductIcons.Ready -= UgcItemIconReady;
        if (sizeSource != null) { sizeSource.SizeChanged -= QueueRelayout; sizeSource = null; }
        UiScale.Changed -= QueueRelayout;
        if (MovieDialog.SceneResizer == this) MovieDialog.SceneResizer = null;
        restoreScale?.Invoke();
        restoreScale = null;
        ChatLog.ReleaseHost(this);     // last: what closes above may still write a line
    }

    Viewport sizeSource;            // the viewport whose size_changed relays the HUD out, while connected

    void QueueRelayout()
    {
        if (relayoutQueued) return;
        relayoutQueued = true;
        CallDeferred(MethodName.Relayout);
    }

    /// <summary>The HUD's dialogs as the client's one stage: drops from one dialog onto another, and main.gfx's drag callbacks.</summary>
    public UiStage UiStage { get; } = new();

    PortraitView portrait;          // the game menu's face portrait, kept across relayouts
    bool relayoutQueued;

    /// <summary>
    /// The window was resized or its screen mode changed. The client builds no dialog again: the render device is reset
    /// and every movie and dialog is kept (CUIService::OnDeviceReset @0x141ade1f0, uiservice.cpp:2829, only stores the new
    /// size and the movies' scale). On the restore, in the order the reset callbacks were added:
    /// <list type="number">
    /// <item>GFxService::vfunc_17 (gfxservice.cpp:101) -> GFxManager::ResizeMovies (gfxmanager.cpp:158): every movie keeps
    /// its stage size from before (UpdateStageSize), gets the new viewport (GFxMovie::vfunc_7) and a SceneResize, the AS3
    /// stage's Event.RESIZE (<see cref="MovieDialog.ResizeViewport"/>);</item>
    /// <item>UISwfEntityManager::vfunc_5 (uiswfentitymanager.cpp:483): every loaded entity's vfunc_17, an open dialog
    /// keeping its position's ratio to the stage (UIDialog::vfunc_17, uidialog.cpp:764);</item>
    /// <item>then UISwfEntityManager::vfunc_1 (:413): every loaded entity's layout, FUN_1422dc450 (uiswfentity.cpp:347);</item>
    /// <item>CUIService::OnDeviceReset: DAT_143af62d4 / DAT_143af62d8 = the new size, then GFxManager::SetMoviesScale
    /// (gfxmanager.cpp:754) with FUN_141276490(width, the UI scale option), stored on every movie but the background.</item>
    /// </list>
    /// The world UI layers (damage effect, the own name tag and HP bar, damage text, and the <see cref="IMovieLayer"/> group:
    /// other players' and npcs' name tags and HP bars) are movies too and take the same new viewport scale, kept with their
    /// state.
    /// STILL-OPEN: SetMoviesScale only stores the scale (GFxMovie::SetScale, gfxmovie.cpp:252) and GFxService's callback,
    /// added at its OnInit before CUIService's (uiservice.cpp:1886), sets the viewports first, so in the client the new
    /// scale may reach the viewports only at the next vfunc_7 or FUN_1422aff10. The callback order between the two services'
    /// OnInit is not traced; here each movie takes the new scale with its new viewport (UiScale.For(window)).
    /// </summary>
    void Relayout()
    {
        relayoutQueued = false;
        if (!IsInsideTree()) return;     // queued before the scene left the tree
        phoneChatRevision = -1;          // another size may be a phone's or none
        var window = ScreenMode.PixelSize(GetWindow());
        u = UiScale.For(window);
        LayoutDungeonReviveCounter(u);
        resizing.Clear();
        CollectMovies(this, resizing);
        AddRootLayers(resizing);
        var before = new (double W, double H)[resizing.Count];
        for (int i = 0; i < resizing.Count; i++) before[i] = resizing[i].ResizeViewport(window);   // ResizeMovies
        RelayoutPhoneBag();
        RelayoutPhoneQuests();
        RelayoutPhoneMap();
        DropPhoneMenuLayout();
        RelayoutPhoneSkills();
        RelayoutPhoneEnchant();
        RelayoutPhoneShop();
        RelayoutPhoneCommunity();
        RelayoutPhoneCommunityQuery();
        RelayoutPhoneMail();
        RelayoutPhoneGuild();
        RelayoutPhoneGuildHouse();
        RelayoutPhoneMarket();
        RelayoutPhoneTrade();
        RelayoutPhonePartySearch();
        optionDialog?.RefreshScaleRange();      // an open Interface tab: the UI scale slider's range follows the window
        damageEffect?.Align(window);
        playerNameTag?.Resize(window);
        playerBar?.Resize(window);
        epGauge?.Resize(window);
        damageText?.Resize(window);
        foreach (var n in GetTree().GetNodesInGroup(IMovieLayer.Group))     // the other world UI movies (ResizeMovies covers every movie)
            if (n is IMovieLayer layer) layer.Resize(window);
        for (int i = 0; i < resizing.Count; i++) resizing[i].RestoreDevice(before[i]);            // vfunc_5: each vfunc_17
        for (int i = 0; i < resizing.Count; i++) resizing[i].LayoutLoaded();                      // vfunc_1: each layout
        if (ShopOpen) shop.ArrangeInventory();                                                    // UIShopDialog::vfunc_18 (uishopdialog.cpp:1356)
        resizing.Clear();
        MeasureTouchPlacesAgain();
    }

    readonly List<MovieDialog> resizing = new();

    /// <summary>GFxManager::ResizeMovies covers every movie: the root's layers (the message box, banner, tooltip and cursor movies,
    /// <see cref="MovieDialog.SceneResizes"/>) are restored with the HUD's own.</summary>
    public static void AddRootLayers(List<MovieDialog> into)
    {
        AddRootLayer(into, MessageBoxLayer.LayerMovie);
        AddRootLayer(into, MessageBoxLayer.NativeLayer);
        AddRootLayer(into, MessageBoxLayer.BannerMovie);
        AddRootLayer(into, TooltipLayer.LayerMovie);
        AddRootLayer(into, MouseCursorLayer.LayerMovie);
    }

    static void AddRootLayer(List<MovieDialog> into, MovieDialog m)
    {
        if (m != null && m.IsInsideTree()) into.Add(m);
    }

    /// <summary>UISwfEntityManager::ResetLayout (@0x1422d21b0, uiswfentitymanager.cpp:384): calls each loaded movie's
    /// default layout pass (UISwfEntity::vfunc_19 -> vfunc_43) and realigns world UI layers.</summary>
    void ResetAllUiLayouts()
    {
        if (!IsInsideTree()) return;
        resizing.Clear();
        CollectMovies(this, resizing);
        AddRootLayers(resizing);
        for (int i = 0; i < resizing.Count; i++) resizing[i].LayoutLoaded();
        resizing.Clear();
        // the chat windows do not go back to their saved places: the browser stacks them (UIMessengerBrowser::vfunc_43)
        if (phoneChat == null && messengers.Count > 0 && messengers[0].Side.Host?.Player is { } stage)
            ChatLog.RestackWindows((int)stage.StageW, (int)stage.StageH, StageMargins.BottomOfStage(hudModel.IsFeatureEnabled(StageMargins.AdventureLevelFeature)));
        var window = ScreenMode.PixelSize(GetWindow());
        damageEffect?.Align(window);
        playerNameTag?.Resize(window);
        playerBar?.Resize(window);
        epGauge?.Resize(window);
        damageText?.Resize(window);
    }

    /// <summary>Reloads dialog positions, chat windows/tabs, and key captions after a settings import.</summary>
    public void ReloadLayoutAfterImport()
    {
        if (!IsInsideTree() || assets == null || hudModel == null) return;
        if (rewardNotify != null) rewardNotify.OriginalToasts = Settings.OriginalRewardToasts;     // the imported option
        SetRememberUtilityPanels(Settings.RememberUtilityPanels);       // before the files are read; nothing is saved over them
        resizing.Clear();
        CollectMovies(this, resizing);
        for (int i = 0; i < resizing.Count; i++)
        {
            var c = resizing[i].Host?.Controller;
            if (c != null && c is not Ms2.Ui.Hud.MessengerController)
                c.ReloadAfterImport();
        }
        resizing.Clear();
        MetersAfterImport();
        // the seen marks only: the client looks for a new learning quest on a completed quest, a level and a server change
        // (@0x140ea1da0, @0x140ea1c00), so an import opens no guide
        learningQuest?.LoadSeen();
        gameMenu?.UpdateNotifyCount(0x4f18);

        if (messengers.Count > 0)
        {
            var parent = messengers[0].Movie.GetParent();
            foreach (var (m, c) in messengers)
            {
                ChatLog.Windows.Remove(c);
                m.Host?.Unload();
                m.QueueFree();
            }
            messengers.Clear();
            var saved = Ms2.Ui.Hud.MessengerBrowser.SavedWindows(CharacterFolder.ForChosen());
            var docs = saved.Count > 0 ? saved : DefaultMessengerFiles(hudModel.Tables.DefaultMessengers);
            foreach (var (doc, file) in docs)
            {
                var c = new MessengerController(doc, file, true, ChatLog);
                WireMessengerItemPreview(c);
                var m = NewChatView(c);
                messengers.Add((m, c));
                parent?.AddChild(m);
            }
        }

        playerInfo?.OnKeyTable();
    }

    /// <summary>The scene's loaded movies (GFxManager's m_mapMovies), in tree order. The field's own movies follow its
    /// viewport themselves (NpcEmoticons), so the field is not walked; the message box and tooltip layers, under the root,
    /// are added by <see cref="Relayout"/>.</summary>
    void CollectMovies(Node n, List<MovieDialog> into)
    {
        for (int i = 0, count = n.GetChildCount(); i < count; i++)
        {
            var c = n.GetChild(i);
            if (c == fieldScene || c is MovieDialog { Released: true }) continue;     // a closed one still being freed
            if (c is MovieDialog m) into.Add(m);
            CollectMovies(c, into);
        }
    }

    /// <summary>
    /// The player's UI scale settings, set before any movie of the game scene is made: CUIService::FUN_141aec9c0
    /// (uiservice.cpp:2932-2951) sets the option's scale ahead of LoadBackgroundMovie. The movies already up at the tree root
    /// (the message box, tooltip and cursor) take a changed scale here, as they leave their own relayout to this scene
    /// (<see cref="MovieDialog.SceneResizes"/>).
    /// </summary>
    void ApplyPlayerScale()
    {
        bool changed = UiScale.SetOptionScale(GameOptions.Current.InterfaceOption.UIScale);
        changed |= UiScale.SetExtraScale(Settings.UiScale);
        changed |= UiScale.SetHudMaxAspect(Settings.HudMaxAspect);
        changed |= UiScale.SetLobby(false);
        if (!changed) return;
        var root = new List<MovieDialog>();
        AddRootLayers(root);
        MovieDialog.Restore(root, ScreenMode.PixelSize(GetWindow()));
    }

    /// <summary>
    /// Lays the HUD out for the window. The client draws its movies into the whole back buffer: every movie's viewport is the
    /// active render target's size (GFxMovie::vfunc_6 / vfunc_7, GFxManager::ResizeMovies), one pixel larger on every side,
    /// with no letterbox and no fixed design size; the dialogs align themselves on the stage that gives (UiScale).
    /// </summary>
    void BuildHud()
    {
        var layer = new CanvasLayer { Layer = UiCanvasOrder.Hud };
        AddChild(layer);
        uiRoot = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        uiRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(uiRoot);
        var window = GetViewport().GetVisibleRect().Size;
        FirstRunScaleBanner.Ensure(this);
        UiScale.Changed -= QueueRelayout;
        UiScale.Changed += QueueRelayout;
        u = UiScale.For(window);
        layer.Offset = UiScale.MovieOrigin;                                  // the movies' viewport (GFxMovie::vfunc_7)
        var constants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        AddChild(damageEffect = new DamageEffect(assets, constants, window, GameOptions.Current.InterfaceOption.DamageEffectAlpha)
        {
            PlayAudio = key => FieldAudio.Instance?.PlayUi(key),
        });                             // UIDamageEffect
        damageEffect.Hp(data.Player.HpCurrent, data.Player.HpMax);
        var nameTag = playerNameTag = new PlayerNameTag(assets, constants, data.Player.Name, window);     // the own PC's UINameTag
        AddChild(nameTag);
        AddChild(playerBar = new PlayerHpBar(assets, constants, nameTag, window));                        // and its UIHpBar
        if (Ms2Godot.Net.LiveSession.Instance == null) playerBar.Spawn(data.Player.HpCurrent, data.Player.HpMax);
        AddChild(tombBar = new TombGaugeBar(assets, constants, () => nameTag.Anchor, window)                          // UITombStoneBar (0x4e64)
        {
            Tomb = () => Ms2Godot.Net.LiveSession.Instance?.Tomb,
            Dead = () => Ms2Godot.Net.LiveSession.Instance?.Me.Dead == true,
            RevivalBlocked = () => Ms2Godot.Net.LiveSession.Instance?.OwnRevivalBlocked == true,
        });
        AddChild(damageText = new DamageText(assets, constants, window));                // UIDamageText
        WatchDamageNumbers();
        WatchMinimapPings();
        WatchPvp();
        WatchPvpTeam();
        WatchPvpGuildTeam();
        WatchStateObserver();
        WatchSeamlessChannel();
        WatchHideAndSeek();
        WatchWorldChampion();
        WatchQuiz();
        WatchMicrogame();
        WatchSurvey();
        WireObserving();                                   // OnRevival's StopObserving runs on every own revival

        HudModel();
        AddChild(epGauge = new PlayerEpGauge(assets, hudModel, nameTag, window));   // MyPC::vfunc_88's UIEpProgress, on the HUD's status events
        WatchOwnSkill();
        ScreenMask();
        NoticeTab(uiRoot, constants);
        PerformanceOnEntry();                                              // the open list's 0x4e7d (uiservice.cpp:744)
        IndividualDpsOnEntry();                                            // the open list's 0x4edf (uiservice.cpp:749)
        ChaosDpsOnEntry();                                                 // the open list's 0x4f23 (uiservice.cpp:751)
        PartyDpsOnEntry();                                                 // opt-in remember utility panel state
        QuestNavigationSlot(uiRoot);
        SmartPushStrip(uiRoot);
        Minimap(uiRoot);
        UpperHud(uiRoot);
        TargetHpBar(uiRoot);
        LapenshardShieldBarPane();      // under the target bar, fed by its hits
        DungeonReviveCounterPane(uiRoot);
        KillCounter(uiRoot);
        ActionTooltipPane(uiRoot, constants);
        GuildFlagTooltipPane(uiRoot);
        SystemTextLines(uiRoot);
        FameContentsNotify(uiRoot);
        CastingGauge(uiRoot);
        StanceGauge(uiRoot);
        GuideEventPane(uiRoot);
        ReconnectNotifySlot(uiRoot);
        Chat(uiRoot);
        Quests(uiRoot);
        PlayerInfo(uiRoot);
        GameMenu(uiRoot);
        EventWidgets(uiRoot);
        LearningQuest();
        WatchDailyMission();
        WatchMapleSurvival();
        if (unwatchCartoonBook == null) WatchCartoonBook();
        WatchWedding();
        if (unwatchPrestige == null) WatchPrestige();
        if (unwatchCouple == null) WatchCouple();
        CharacterAbility();
        if (unwatchMeso == null) WatchMeso();
        WatchGlobalPortal();
        WhisperNotify(uiRoot);
        RecallScrollNotify(uiRoot);
        WatchSystemMail();
        WatchDtAttend();
        WatchDtEvent();
        WatchStarShop();
        WatchSnowman();
        WatchStampEvent();
        HighlightMenu(uiRoot);
        WatchTaxiFound();
        Mastery();
        SystemMenuFacts();
        MassiveEventPane();
        if (unwatchTriggerTimer == null) WatchTriggerTimer();
        if (unwatchTypingGame == null) WatchTypingGame();
        if (unwatchPvpObserver == null) WatchPvpObserver();
        if (unwatchRoomTimer == null) RoomTimerPane();
        if (unwatchEventField == null) EventFieldPane();
        if (unwatchSidePopup == null) SidePopupPane();
        if (unwatchDuelBar == null) NpcDuelHpBarPane();
        if (unwatchPhotoStudio == null) WatchPhotoStudio();
        if (unwatchPhotoMode == null) WatchPhotoMode();
        MessageBoxLayer.Ensure(this);       // the client's one message box layer (CUIService::CreateAllDialogs)
        BindBoxAnswers();
        TooltipLayer.Ensure(this);          // and its one tooltip movie (GFxManager LoadTooltipMovie)
        MouseCursorLayer.Ensure(this);      // and the cursor movie (GFxManager LoadMouseCursorMovie)
#if MS2_DEVTOOLS
        CreativeMenu.Install(this, assets, hudModel);   // the debug item browser, MS2_DEBUG=1 only (game/devtools)
#endif
    }

    CanvasLayer screenMaskLayer;        // CommonDepth.ScreenMask (10): over the damage text and action guide, under the HUD
    MovieDialog screenMask;             // UIScreenMask (0x4e55), kept across relayouts

    /// <summary>
    /// UIScreenMask (uiscreenmask.cpp), shown at field entry: UISceneGame::vfunc_55 (WorldLoadComplete, @0x141ac78a0) runs
    /// FindObject(0x4e55)->vfunc_2 = LoadSwf(10). The scene's first field makes it here; a field move unloads it
    /// (<see cref="WorldUnLoadComplete"/>: vfunc_56 runs its vfunc_3, FUN_1422dc080) and the new field's load complete makes
    /// it again with that field's bgMask (<see cref="WorldLoadComplete"/>). Every field loads it; one without a bgMask
    /// makes no load call, so it shows nothing. A resize lays it out again (vfunc_43).
    /// </summary>
    void ScreenMask()
    {
        if (screenMask != null) return;
        if (worldLoadPending) return;       // unloaded by a field move: made again at the new field's load complete
        string bgMask = "";
        try { bgMask = FieldData.FindByXBlock(assets.Packs, xblock)?.BgMask ?? ""; } catch (Exception ex) { GD.PushWarning("screen mask field data: " + ex.Message); }
        // between the world UI layers (5) and the HUD (10); the movie draws only while its CommonDepth layer is shown
        screenMaskLayer = new CanvasLayer { Layer = UiCanvasOrder.ScreenMask, Offset = UiScale.MovieOrigin };
        MovieLayerHost.Bind(screenMaskLayer, Ms2.Ui.CommonDepth.ScreenMask);
        AddChild(screenMaskLayer);
        screenMask = new MovieDialog(assets, new Ms2.Ui.Hud.ScreenMaskController(bgMask), hudModel, ScreenMode.PixelSize(GetWindow()));
        screenMaskLayer.AddChild(screenMask);
    }

    SystemMenuController systemMenu;    // UISystemMenuDialog (0x4e21), its C++ side while the menu is loaded
    MovieDialog systemMenuMovie;        // its movie (uisystemmenudialog), from open until OnEndClose
    CanvasLayer systemMenuLayer;        // dialogs over the HUD (UIDialog m_e0: layer 4); no offset, MovieDialog places itself
    Func<string, string> commonStrings;
    Dictionary<string, string> channelGroupNames;
    int? menuMapType, menuFieldId; string menuGroup = "";
    UiModel menuModel;

    /// <summary>OnSelectCharacter (@0x141b14600): SendRequestQuit; the game flow goes back to character select.</summary>
    public static event Action SystemMenuSelectCharacter;
    /// <summary>OnGameExit (FUN_1418fc760, uichatballoon.cpp:467): FUN_140d73bc0(0x288 s_msg_game_over, 0x17, 0, "gameexit").</summary>
    static void ShowGameExitBox(Func<string, string> common) =>
        Ms2.Ui.Hud.QuitFlow.ShowExitConfirm(common);

    /// <summary>A scripted click on the shown box's button <paramref name="n"/>.</summary>
    public void ClickMessageBox(int n) => MessageBoxLayer.Instance?.Click(n);

    public bool MessageBoxShown => MessageBoxLayer.Instance?.Shown == true;

    /// <summary>
    /// The system menu's field facts, read with the HUD: the map type (the leave entry) and the channel group (the channel
    /// rows' prefix; none when the client country is 2, DAT_143ab0248).
    /// </summary>
    /// <summary>The current field's CFieldData::m_nMapType; null when the field has no field data.</summary>
    int? CurrentFieldMapType()
    {
        try { return FieldData.FindByXBlock(assets.Packs, xblock)?.MapType; }
        catch (Exception ex) { GD.PushWarning("field data: " + ex.Message); return null; }
    }

    void SystemMenuFacts()
    {
        if (commonStrings == null)
        {
            var strings = new GameStrings(assets.Packs, assets.Language);
            commonStrings = strings.Common();
            try { channelGroupNames = strings.Table("channelgroupname", "name"); } catch (Exception ex) { GD.PushWarning("channel group names: " + ex.Message); channelGroupNames = new(); }
        }
        FieldData fd = null;
        try { fd = FieldData.FindByXBlock(assets.Packs, xblock); } catch (Exception ex) { GD.PushWarning("system menu field data: " + ex.Message); }
        menuMapType = fd?.MapType;
        menuFieldId = fd?.Id;
        menuGroup = fd != null && channelGroupNames.TryGetValue(fd.ChannelGroupId.ToString(), out var g) ? g : "";
    }

    /// <summary>GetCurrentChannel: the live session's, else the offline server's one channel (1).</summary>
    static int LiveChannel() => Ms2Godot.Net.LiveSession.Instance is { } l && l.CurrentChannel != 0 ? l.CurrentChannel : 1;

    /// <summary>GetFieldChannelGroupId (@0x141bd98f0): the field's channel group id, 0 without field data.</summary>
    int FieldChannelGroup()
    {
        try { return FieldData.FindByXBlock(assets.Packs, xblock)?.ChannelGroupId ?? 0; }
        catch (Exception e) { GD.PushWarning("channel group: " + e.Message); return 0; }
    }

    /// <summary>UIServerListDialog::BuildChannelList's rows for the current server (DynamicChannel kind 1: ascending, those above the field's limit left out), else just the current one.</summary>
    ChannelRow[] LiveChannels()
    {
        if (channelLoadFixture >= 0 && Ms2Godot.Net.LiveSession.Instance == null) return new[] { new ChannelRow(1), new ChannelRow(2), new ChannelRow(3) };
        if (Ms2Godot.Net.LiveSession.Instance is not { } l || l.ChannelTabs.Count == 0) return new[] { new ChannelRow(LiveChannel()) };
        var ids = l.ChannelIds(FieldChannelGroup());
        var rows = new ChannelRow[ids.Count];
        for (int i = 0; i < rows.Length; i++) rows[i] = new ChannelRow(ids[i]);
        return rows;
    }

    /// <summary>The server event listeners' Notify (UIServerEventDispatcher::vfunc_1, after a DynamicChannel): the open system menu and the minimap rebuild their channel lists.</summary>
    void ChannelsChanged() => RebuildChannelLists(keepMinimapListOpen: false);

    /// <summary>Server extension ChannelLoad answer: the lists rebuild with the load words; the minimap's list stays open when the
    /// player opened it (its buildChannelList closes it, and the ask went out on that open).</summary>
    void ChannelLoadsChanged() => RebuildChannelLists(keepMinimapListOpen: true);

    /// <summary>The connected server's balance numbers came or went: the bars and the chat prices already drawn from the old ones.</summary>
    void BalanceNumbersChanged()
    {
        if (expBarMovie?.Host is { Entity: not null, Controller: Ms2.Ui.Hud.ExpBarController bar }) bar.UpdateExp(3);
        adventureBar?.RefreshPoint();
        foreach (var window in ChatLog.Windows) window?.RefreshPrices();
    }

    void RebuildChannelLists(bool keepMinimapListOpen)
    {
        if (systemMenu is { IsClosed: false } menu)
        {
            menu.CurrentChannel = LiveChannel();
            menu.Channels = LiveChannels();
            menu.Notify();
        }
        if (minimapSide != null)
        {
            var rows = LiveChannels();
            var ids = new int[rows.Length];
            for (int i = 0; i < ids.Length; i++) ids[i] = rows[i].Id;
            minimapSide.Model.Field.Channel = LiveChannel();
            minimapSide.Model.Field.Channels = ids.Length > 0 ? ids : new[] { LiveChannel() };
            minimapSide.ChannelGroupName = menuGroup;
            minimapSide.Notify(keepMinimapListOpen);
        }
    }

    /// <summary>UISystemMenuDialog::vfunc_79 (uisystemmenudialog.cpp:282) and UIMinimapDialog::vfunc_79 (uiminimapentity.cpp:1385): on GameToGame error != 0, restore the current channel selection.</summary>
    void OnGameToGameFailed(byte _)
    {
        if (systemMenu is { IsClosed: false } menu)
        {
            menu.CurrentChannel = LiveChannel();
            menu.SelectCurrentChannel();
        }
        if (minimapSide != null)
        {
            minimapSide.Model.Field.Channel = LiveChannel();
            minimapSide.ApplySelectedChannel();
        }
    }

    /// <summary>WorldService::FUN_141bc80c0 for the dialogs' OnChangeChannel: false offline (there is no server to ask).</summary>
    static bool ChangeChannel(int channel) => Ms2Godot.Net.LiveSession.Instance?.RequestChannel(channel) ?? false;
    /// <summary>Server extension ChannelLoad: the live session's load for a channel row, null offline or with no load (the offline
    /// load-word shot's fixture: channels 1 to 3 busy, normal and quiet).</summary>
    int? LiveChannelLoad(int channel) => channelLoadFixture >= 0 && Ms2Godot.Net.LiveSession.Instance == null
        ? channel switch { 1 => 90, 2 => 50, 3 => 10, _ => null }
        : Ms2Godot.Net.LiveSession.Instance?.ChannelLoad(channel);

    int channelLoadFixture = -1;        // --channel-load-fixture N: offline channels 1-3 with a load each; 1 opens the minimap's channel list

    /// <summary>A notice by common string id: OnServerEnter's 0x2d7 is a chat line (FUN_1412751b0(text, 0x14)); the
    /// refusals of FUN_141bc80c0 are system notices (FUN_141275260(id, 1, 1)).</summary>
    void ChannelNotice(int id, int arg)
    {
        string text = hudModel.Tables.Common(Ms2.Formats.Text.CommonStringIds.Key(id));
        if (string.IsNullOrEmpty(text)) return;
        if (arg >= 0) text = text.Replace("{0}", arg.ToString());
        if (id == 0x2d7) ChatLog.AddSystemLine(text, Ms2.Ui.Hud.TalkKind.SystemNotice);
        else SystemNoticeText(text);
    }

    /// <summary>
    /// UISystemMenuDialog::vfunc_65 (OpenDialog, FUN_141924680): CloseAllDialogs, then the movie loads (LoadSwf) and the
    /// controller's OnLoadInit / OnLoadComplete fill it. Offline the server has one channel, the current one (1).
    /// </summary>
    void OpenSystemMenu()
    {
        CloseAllDialogs();
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the system menu runs interpreted");
        menuModel ??= NewModel();
        var c = new SystemMenuController
        {
            MapType = menuMapType,
            Global = LobbyFeatures.RegionOf(assets.Packs) == 2,
            LeaveText = menuMapType is int t ? SystemMenuController.LeaveButtonText(t, commonStrings, dungeonName: MenuDungeonName(),
                global: LobbyFeatures.RegionOf(assets.Packs) == 2) : null,
            ChannelWord = commonStrings("s_word_ch") ?? "",
            ChannelGroupName = menuGroup,
            CurrentChannel = LiveChannel(),
            Channels = LiveChannels(),
            ChangeChannel = ChangeChannel,
            ChannelLoad = LiveChannelLoad,
            RedCircle = agreementReminder,   // m_198, kept by SetRedCircle (the dialog is made on each open here)
        };
        c.SelectCharacter += () => SystemMenuSelectCharacter?.Invoke();
        c.GameExit += () => ShowGameExitBox(commonStrings);
        var live = Ms2Godot.Net.LiveSession.Instance;
        live?.RequestChannelLoad();   // server extension ChannelLoad: the answer rebuilds the open list through ChannelsChanged
        c.FieldId = () => live?.FieldId;
        c.DungeonName = MenuDungeonName;
        c.RoomHasRevivalLimit = () => live != null && live.DungeonRoomId != 0 && dungeonRooms?.GetRoom(live.DungeonRoomId) is { DefaultRevivalLimitCount: > 0 };
        c.LeaveBoxSeconds = () => (slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs)).Int("RoomExitWaitSecond", 10);
        c.Send = p => live?.SendRevival(p);
        c.UgcOxHost = () => ugcOxHost;
        c.ReplaceObjectAndValueWords = ReplaceWords;
        c.LeaveHome += LeaveHome;
        c.OpenGameOption += OpenGameOption;
        if (systemMenuLayer == null) AddChild(systemMenuLayer = new CanvasLayer { Layer = UiCanvasOrder.Dialogs });
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (systemMenuMovie == m) { systemMenuMovie = null; systemMenu = null; }
            gameMenu?.OnDialogClosed(0x4e21);
        };
        systemMenu = c; systemMenuMovie = m;
        systemMenuLayer.AddChild(m);
        gameMenu?.OnDialogOpened(0x4e21);
    }

    /// <summary>GetDungeonName (@0x140cd7d20): string table 3 (the map names) by the current field id (the live field's, else
    /// the field data's); "" without one.</summary>
    string MenuDungeonName() => (Ms2Godot.Net.LiveSession.Instance?.FieldId ?? menuFieldId) is int fid ? menuModel?.Tables.MapName(fid) ?? "" : "";

    /// <summary>
    /// Esc in the field, FUN_1418fcb70 (uichatballoon.cpp:523-555), in its order as far as this HUD has its parts
    /// (<see cref="Ms2.Ui.Hud.FieldEsc.Run"/> holds the UI's own three): the game option dialog takes it first, the
    /// shown tooltips close (GFxManager::CloseTooltips), the cut-scene movie (CutSceneMovie.TakesEsc, between the tooltips and the tip), fishing is not in it, then the
    /// guide's text tip takes Esc (SkipTextTip); a focused text field keeps Esc (the chat input takes it in _Input), and
    /// an NPC talk takes it itself (FUN_141275080 is 0 while talking). With a closable dialog open
    /// (FUN_141274ff0, unit_141274d10_uihelpers.cpp) Esc closes all of them when the interface option EnableCloseAllDlg is
    /// on and is otherwise left; with none it toggles the system menu: ToggleDialog(0x4e21) = FUN_1419246f0, open when
    /// vfunc_55 (closed and unloaded), else vfunc_67 (close). The cut-scene movie's own key handler (UICutSceneMovie::vfunc_13
    /// @0x14190f510) runs before all of this (layer 2, before the cinematic pane's layer 4: FieldEsc.CutScenePanesKey) and asks its exit box (CutSceneMovie.AskExitOnEsc); at a playing movie
    /// (FUN_1419102c0) the field's Esc then only returns, without a skip (uichatballoon.cpp:528-530).
    /// </summary>
    public void Escape()
    {
        if (assets == null) return;
        if (ExitPhotoModeOnEscape()) return;
        ExitItemPreviewHud();
        if (Ms2.Ui.Hud.FieldEsc.CutScenePanesKey(                                       // the movie pane's layer (2) is asked before the cinematic's (4)
                () => Ms2Godot.Net.LiveSession.Instance?.Movie.AskExitOnEsc() == true,  // UICutSceneMovie::vfunc_13: box 0x88c
                () => CinematicEscape(Input.IsKeyPressed(Key.Shift)))) return;          // UICutSceneCinematic's key handler
        // the option dialog's own key handler (UIGameOptionDialog::vfunc_13 @0x141942b10, walked by
        // UISwfEntityManager::FUN_1422d1c20 on vfunc_9() / EntityShown) runs under any non-UiHidden sub scene;
        // the field's Esc only under 0x620001d
        if (!Ms2.Ui.Hud.FieldEsc.Runs(MovieLayerHost.Layers.CurrentSubScene))
        {
            if (MovieLayerHost.Layers.CurrentSubScene != SubSceneId.UiHidden) optionDialog?.OnKey(true);
            return;
        }
        if (Ms2.Ui.Hud.FieldEsc.Run(
                () => optionDialog != null && optionDialog.OnKey(true),            // UIGameOptionDialog::vfunc_13 @0x141942b10 takes Esc
                () => TooltipLayer.Instance?.Controller?.DestroyTooltips() == true,  // CloseTooltips, the first step
                () => GuideEvent?.SkipTextTip() == true,                            // the guide's text tip (FUN_1418fcb70, uichatballoon.cpp:531)
                () => Ms2Godot.Net.LiveSession.Instance?.Movie.TakesEsc() == true))   // UICutSceneMovie plays: the field's Esc returns
            return;
        if (AnyClosableDialogOpen())
        {
            if (GameOptions.Current.InterfaceOption.EnableCloseAllDlg) CloseAllDialogs();
            return;
        }
        // uichatballoon.cpp:543-547: with no closable dialog open, fishing takes Esc first (ToggleFishing(0): SendFishingMode1)
        if (Ms2Godot.Net.LiveSession.Instance is { Fishing.Fishing: true } fishing) { fishing.FishingStop(); return; }
        if (systemMenu == null || systemMenu.IsClosed) OpenSystemMenu();
        else systemMenu.Close();
    }

    /// <summary>FUN_141274ff0: a closable dialog (one without flag 1, so not the system menu) is open: the HUD's own
    /// dialogs, then the registry's (DialogGates.AnyClosable).</summary>
    bool AnyClosableDialogOpen() => (questLog != null && questLogSide?.IsClosed == false) || WorldMapOpen || optionHost?.IsClosed == false
                                    || inventory?.IsClosed == false || myInfo?.IsClosed == false
                                    || AchieveOpen || MailOpen || MailSendOpen || PcInfoOpen
                                    || CommunityOpen || CommunityQueryOpen || KeySettingSelectOpen || KeyboardGuideOpen
                                    || Ms2.Ui.Hud.DialogGates.AnyClosable(MovieDialog.Live);

    /// <summary>CUIService::CloseAllDialogs: closes every closable dialog (vfunc_67).</summary>
    void CloseAllDialogs()
    {
        if (questLog != null && questLogSide?.IsClosed == false) questLogSide.Close();
        if (WorldMapOpen) worldMapSide.Close();
        if (optionHost?.IsClosed == false) optionHost.Movie.Close();
        if (inventory?.IsClosed == false) inventory.Close();
        if (myInfo?.IsClosed == false) myInfo.Close();
        if (AchieveOpen) achieve.Close();
        if (FamePointBoardOpen) famePointBoard.Close();
        if (MailOpen) mail.Close();
        if (MailSendOpen) mailSend.Close();
        if (PcInfoOpen) pcInfo.Close();
        if (CommunityQueryOpen) communityQuery.Close();
        if (CommunityOpen) community.Close();
        if (KeySettingSelectOpen) keySettingSelect.Close();
        if (KeyboardGuideOpen) keyboardGuide.Close();
        if (SkillCompactOpen) skillCompact.Close();
        Ms2.Ui.Hud.DialogGates.CloseAll(MovieDialog.Live);
    }

    Ms2.Formats.Options.GameOptionDialog optionDialog;      // UIGameOptionDialog (0x4ef3), its C++ side, kept between opens as the client keeps it
    GameOptionHost optionHost;
    MovieDialog optionMovie;            // its movie (uigameoptiondialog), from open until OnEndClose

    /// <summary>
    /// UISystemMenuDialog::OpenGameOptionDialog @0x141b14560 (page 1 or 6) and FUN_1418fc760's OnGameOption (page 0, no
    /// SetTab): SetTab, then CUIService::OpenDialog(0x4ef3) = FUN_141924680, which opens only a closed dialog (vfunc_65
    /// @0x141924a10 checks vfunc_55).
    /// </summary>
    bool agreementReminder;             // the agreement red circle on the menu icons (CPersonalInfoAgreement::FUN_141262090)

    /// <summary>FUN_141262090's menu icons: UIGameMenuDialog::SetNotifyRedCircle7Flag and UISystemMenuDialog::SetRedCircle.</summary>
    void SetAgreementReminder(bool show)
    {
        agreementReminder = show;
        gameMenu?.SetNotifyRedCircle7Flag(show);
        if (systemMenu != null) systemMenu.RedCircle = show;
    }

    /// <summary>The graphic option's enchant effect apply (gameoption.cpp:1442-1448): WorldService FUN_141bd41d0 (on) or
    /// FUN_141bd4260 (off), worldservice_1.cpp:7271-7292, over every PC of the field, the own one and the others.</summary>
    static void ToggleEnchantGlows(bool on)
    {
        int own = Ms2Godot.Look.PlayerLook.RefreshEnchantGlows(on);
        int others = Ms2Godot.Net.LiveSession.Instance?.RefreshRemoteEnchantGlows(on) ?? 0;
        GD.Print($"enchant effect {(on ? "on" : "off")}: {own} own, {others} other characters");
    }

    /// <summary>The options host and its dialog model, made on first use (the house visit question needs the host's agreement before the dialog opens).</summary>
    void EnsureOptionHost()
    {
        if (optionDialog != null) return;
        optionHost = new GameOptionHost(this, assets.Packs, commonStrings)
        {
            DamageEffectAlpha = a => damageEffect?.SetAlpha(a),
            MonsterGaugeValueShown = show => TargetBar?.SetHpTextVisible(show),
            OnlyMyEffectToMonster = only => TargetBar?.SetBuffFilter(only),
            ExpValueShown = show =>
            {
                (expBarMovie?.Host?.Controller as Ms2.Ui.Hud.ExpBarController)?.SetPointVisible(show);
                adventureBar?.SetPointVisible(show);
            },
            FrameRateShown = ShowPerformance,
            MouseControlApplied = on => { (field ?? FindField(this))?.SetMouseControl(on); upperHudSide?.SetMouseMode(on); },
            KeySettingSelectAsked = () => { if (!KeySettingSelectOpen) OpenKeySettingSelect(); },
            UiLayoutReset = ResetAllUiLayouts,
            UiScaleApplied = _ => QueueRelayout(),
            IsInstrumentPlaying = () => instrumentManager is { Refs: > 0 },
            InstrumentVolumeUpdated = () => instrumentManager?.UpdateVolume(true),
            IndividualMeterShown = ShowIndividualDps,
            ChaosMeterShown = ShowChaosDps,
            EnchantEffectToggled = ToggleEnchantGlows,
        };
        optionHost.AgreementReminder += SetAgreementReminder;
        optionHost.InputOptionChanged += NotifyGameOptionInput;
        optionHost.HasTutorial = FieldHasTutorial;
        if (hudModel?.Keys is { } k && !k.IsEmpty) optionHost.Keys = k;
        optionHost.QuickSlots = new OptionQuickSlots(this);
        optionDialog = optionHost.Dialog = new Ms2.Formats.Options.GameOptionDialog(optionHost);
        var ownOptions = new ExperimentalOptions
        {
            RememberUtilityPanelsChanged = ApplyRememberUtilityPanels,
            OriginalRewardToastsChanged = on => { if (rewardNotify != null) rewardNotify.OriginalToasts = on; },
            OriginalWindowsChanged = () => { ShowNativeParts(); ReplaceShopView(); },
            WorldMapZoomGlideChanged = _ => ApplyWorldMapZoomGlide(),
            MenuButtonLabelsDefault = MenuButtonLabelsDataDefault,
            CloseOptions = () => { optionDialog?.DropAllChanges(); optionDialog?.Close(); },
        };
        optionDialog.AddOwnPages(ownOptions);
    }

    GameOptionHost ImportOptionHost()
    {
        if (assets == null) return null;
        EnsureOptionHost();
        return optionHost;
    }

    void ApplyRememberUtilityPanels(bool on)
    {
        SetRememberUtilityPanels(on);
        if (!on) return;
        minimapSide?.SaveTransform();
        questGuideSide?.SaveTransform();
        individualDps?.SaveTransform();
        partyDps?.SaveTransform();
        chaosDps?.SaveTransform();
    }

    void SetRememberUtilityPanels(bool on)
    {
        if (minimapSide != null) minimapSide.RememberState = on;
        if (questGuideSide != null) questGuideSide.RememberState = on;
        if (individualDps != null) individualDps.RememberState = on;
        if (partyDps != null) partyDps.RememberState = on;
        if (chaosDps != null) chaosDps.RememberState = on;
    }

    /// <summary>The meters after a settings import, open or closed as at a field entry with the imported files. They skip the
    /// options' apply of the import (<see cref="SettingsBackupHost.Applying"/>), which would write its own state into the files
    /// first.</summary>
    void MetersAfterImport()
    {
        static bool Open(string type, bool option) =>
            (Settings.RememberUtilityPanels ? Ms2.Ui.Hud.UtilityPanelState.ReadOpen(CharacterFolder.ForChosen(), type) : null) ?? option;
        if (IndividualDpsOpen && !Open("IndividualDPSDialog", IndividualMeterOn())) individualDps.CloseFromOptions();
        else if (!IndividualDpsOpen) IndividualDpsOnEntry();
        if (ChaosDpsOpen && !Open("ChaosDPSDialog", ChaosMeterOn())) chaosDps.CloseKeepingTheGroup();
        else if (!ChaosDpsOpen) ChaosDpsOnEntry();
        if (PartyDpsOpen && !Open("PartyDPSDialog", true)) partyDps.CloseKeepingTheGroup();     // no option of its own
        else if (!PartyDpsOpen) { partyDpsRestored = false; PartyDpsOnEntry(); }
    }

    void ApplyMinimapOptions()
    {
        if (minimapSide == null) return;
        minimapSide.TabToggleMode = Settings.MinimapTabToggle;
        minimapSide.WheelZoom = Settings.MinimapWheelZoom;
    }

    void OnMinimapLayerChanged(int _, bool __)
    {
        if (MovieLayerHost.Layers.CurrentSubScene != SubSceneId.Field) minimapSide?.DismissToggledTab();
    }

    void OnFieldMoveCoverRaised() => minimapSide?.DismissToggledTab();

    /// <summary>The world map zoom animation option, from the option page or a settings import: an open glide ends at its
    /// step when it turns off.</summary>
    void ApplyWorldMapZoomGlide()
    {
        if (worldMapSide != null) worldMapSide.ZoomGlide = Settings.WorldMapZoomGlide;
    }

    /// <summary>The world map's layer hid (Hide UI, a cutscene, the screenshot mode): a glide ends at its step at once, so
    /// nothing is held while the map is not drawn.</summary>
    void OnWorldMapLayerChanged(int _, bool __)
    {
        if (worldMap != null && !MovieLayerHost.Layers.IsVisible(worldMap.DepthLayer)) worldMapSide?.SettleZoom();
    }

    Ms2.Ui.Hud.HouseVisitQuestion houseVisit;

    /// <summary>The ResponseCube 0x14 tail (scenestategame.cpp:10231-10236): with a home, FUN_141262180 (the visit question) when the message box layer
    /// is free, then always FUN_141262650 (after an answer, the home menu's OnHomePriority).</summary>
    void OnHomeInfoApplied(bool _)
    {
        if (liveHome == null || liveHome.Home.HasNoHome) return;
        if (Ms2.Ui.Hud.MessageBoxQueue.IsIdle)
        {
            if (commonStrings == null) SystemMenuFacts();
            EnsureOptionHost();
            houseVisit ??= new Ms2.Ui.Hud.HouseVisitQuestion(new HouseVisitHost(liveHome, optionHost, commonStrings, FieldHasTutorial,
                show => gameMenu?.SetNotifyRedCircle16Flag(show), () => { if (HomeMenuOpen) homeMenu.OnHomePriority(); }));
            houseVisit.Ask();
        }
        houseVisit?.AfterAnswer();     // only an answered question (made above) has work here
    }
    Ms2Godot.Net.LiveSession liveHome;

    void OpenGameOption(int page)
    {
        if (GuideRefusesOpen("GameOptionDialog")) return;
        minimapSide?.DismissToggledTab();
        EnsureOptionHost();
        if (page != 0) optionDialog.SetTab(page);
        if (!optionHost.IsClosed) return;
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the options dialog runs interpreted");
        menuModel ??= NewModel();
        if (systemMenuLayer == null) AddChild(systemMenuLayer = new CanvasLayer { Layer = UiCanvasOrder.Dialogs });
        var c = new GameOptionController { Dialog = optionDialog };
        optionHost.Movie = c;
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (optionMovie == m) { optionMovie = null; optionHost.Movie = null; }
        };
        optionMovie = m;
        systemMenuLayer.AddChild(m);
    }

    public bool SystemMenuOpen => systemMenu?.IsOpen == true;
    /// <summary>Scripted runs: the inventory dialog is open.</summary>
    public bool InventoryOpen => inventory?.IsClosed == false;

    /// <summary>A scripted click on one of the system menu movie's named children (the centre of its bounds), for proof
    /// runs; <paramref name="row"/> clicks that row of a list's renderers instead.</summary>
    public void ClickSystemMenu(string name, int row = -1) => ClickMovie(systemMenuMovie, name, row);

    /// <summary>The open options dialog's movie for the option shots, null (with a warning) when it is not open.</summary>
    MovieDialog OptionDialogMovie(string shot)
    {
        foreach (var m in FindMovies(GetTree().Root))
            if (m.Host.Id == "uigameoptiondialog") return m;
        GD.PushWarning($"{shot}: the options dialog is not open");
        return null;
    }

    /// <summary>The --uigen-option-category shot: entry <paramref name="index"/> of the options dialog's side list picked,
    /// as a click on it does (the movie's onCategory).</summary>
    void PickOptionCategory(int index)
    {
        if (OptionDialogMovie("option category") is not { } movie) return;
        var h = movie.Host;
        h.Set(h.Get(h.Entity, "m_category"), "selectedIndex", index);
        h.Invoke(h.Entity, "onCategory", (object)null);
    }

    /// <summary>The --uigen-option-scroll shot: the options page's scroll bar set to <paramref name="position"/> (clamped by
    /// the bar), as dragging it does.</summary>
    void ScrollOptionPage(double position)
    {
        if (OptionDialogMovie("option scroll") is not { } movie) return;
        movie.Host.Set(movie.Host.Get(movie.Host.Entity, "m_scrollBar"), "position", position);
    }

    /// <summary>A shot's click on the movie's named child (a list's row when <paramref name="row"/> is set), the pointer then leaving.</summary>
    static void ClickMovie(MovieDialog movie, string name, int row = -1)
    {
        if (movie == null) return;
        var h = movie.Host;
        object target = h.Child(name);
        if (target != null && row >= 0) target = h.Invoke(target, "getRendererAt", row);
        if (target is not Ms2.Avm2.Flash.AsDisplayObject d) { GD.PushWarning($"shot click: no {name} {row}"); return; }
        var b = d.GetBounds(null);
        movie.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        movie.Player.MouseMove(0, 0);       // the pointer leaves the movie, as after a hand click (no hover state in a shot)
    }

    // ---- top bar: uiupperhuddialog run by its own ActionScript, UIUpperHudDialog's C++ side as UpperHudController ------

    MovieDialog upperHud;
    UiModel upperHudModel;
    Ms2.Ui.Hud.UpperHudController upperHudSide;

    /// <summary>
    /// The short commit this build was made from, for the upper HUD's version field (the development client's watermark), in
    /// a non-release build only; "" in a release build and when the build was made outside a git tree. The SDK stamps the
    /// commit at build time as the "+sha" part of the assembly's informational version; nothing runs git at game start. Perf
    /// gate runs keep the release form (UpperHud), so the commit never varies their numbers.
    /// </summary>
    static string ShortBuildCommit()
    {
#if MS2_DEVTOOLS
        string info = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(
            typeof(HudScene).Assembly)?.InformationalVersion ?? "";
        int plus = info.IndexOf('+');
        if (plus < 0) return "";
        string sha = info[(plus + 1)..];
        return sha.Length > 9 ? sha[..9] : sha;
#else
        return "";
#endif
    }

    /// <summary>
    /// The clock, mesos, merats and the buttons at the top (UIUpperHudDialog, uiupperhuddialog.cpp). The mesos and merats are
    /// shown only; the features the controller tests are the client's (feature.xml by name). Kept across relayouts.
    /// </summary>
    void UpperHud(Control ui)
    {
        var model = upperHudModel = StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language)));
        if (GatePath != null) model.ServerTime = () => GateClock;   // the perf gate: no minute change mid-run
        else model.ServerTime = UiModel.ServerClock(() => Ms2Godot.Net.LiveSession.Instance?.ServerTime);
        model.Features.Clear();
        foreach (int id in new[] { Ms2.Ui.Feature.SearchTooltip, Ms2.Ui.Feature.InputMode, Ms2.Ui.Feature.GamePad, Ms2.Ui.Feature.VersionText, Ms2.Ui.Feature.Merat,
            Ms2.Ui.Feature.PvPRankingDuelMode, Ms2.Ui.Feature.ItemSocketSystem, Ms2.Ui.Feature.HabiToken, Ms2.Ui.Feature.ReverseRaid01,
            Ms2.Ui.Feature.Mentoring, Ms2.Ui.Feature.MesoMarketToken, Ms2.Ui.Feature.RedMerat, Ms2.Ui.Feature.MeratMessage })
            if (id <= Ms2.Ui.FeatureTable.Names.Length && Ms2.Ui.LobbyFeatures.IsEnabledByName(assets.Packs, Ms2.Ui.FeatureTable.Names[id - 1]))
                model.Features.Add(id);
        model.Player.Mesos = data.Mesos;
        SeedWallet(model.Player);
        upperHudSide = new Ms2.Ui.Hud.UpperHudController { MouseMode = GameOptions.MouseControl.Value, GamePadMode = GameOptions.GamePad.Use,
            Maids = () => Ms2Godot.Net.LiveSession.Instance?.Maids, ServerTime = MasteryNow,
            Language = ClientLanguageIndex, BuildCommit = GatePath != null ? "" : ShortBuildCommit() };
        upperHudSide.GamePadClick += use => GameOptions.SetGamepadEnabled(GameOptions.GamePad, use, use);
        GameOptions.GamepadEnabledChanged -= OnGamepadEnabled;
        GameOptions.GamepadEnabledChanged += OnGamepadEnabled;
        GameOptions.GamepadSearchNotice -= OnGamepadSearchNotice;
        GameOptions.GamepadSearchNotice += OnGamepadSearchNotice;
        // a Godot signal, not a C# event: dropping a handler that was never connected logs an error, so the flag guards both ways
        if (!joyConnectionHooked) { Input.JoyConnectionChanged += OnJoyConnection; joyConnectionHooked = true; }
        Ms2Godot.Movement.PadPoll.Watch();   // the pads' mapping and connect lines, also with the pad option off
        if (Ms2Godot.Movement.PadPoll.Enabled || Ms2Godot.Movement.PadPoll.HasConnectedPad)
            FrontEndPadLayer.Ensure(this);   // virtual keyboard sync on text field focus while pad is in use
        upperHudSide.ToggleDictionary += ToggleGameDictionary;
        upperHudSide.ToggleFishingBook += ToggleFishingBook;
        upperHudSide.ToggleTokenPocket += ToggleTokenPocket;
        upperHudSide.ToggleMaidStatus += ToggleManufactureStatus;
        upperHudSide.ToggleKeySettingSelect += ToggleKeySettingSelect;
        upperHudSide.ToggleKeyboardGuide += ToggleKeyboardGuide;
        upperHudSide.PcBangClick += OnUpperHudPcBangClick;
        upperHud = new MovieDialog(assets, upperHudSide, model, ScreenMode.PixelSize(GetWindow()));
        ui.AddChild(upperHud);
        WatchPcBang();
        WatchNotices();
        WatchSmartRecommend();
        WatchLivePlayer(model);     // live, the mesos of ServerEnter and the Meso packets (status event 8)
    }

    /// <summary>The target HP bar (UIUpperHpBar, uiupperhpbar.cpp), run by its movie; kept across relayouts.</summary>
    void TargetHpBar(Control ui)
    {
        TargetBar = new Ms2.Ui.Hud.UpperHpBarController
        {
            DisplayHpValue = GameOptions.Current?.StatusOption?.DisplayMonsterGaugeValue ?? true,
            BuffFilter = GameOptions.Current?.StatusOption?.DisplayOnlyMyEffectToMonster ?? false,
            BuffFilterOverride = Settings.BossDebuffFilter,
            ExpiringPulse = Settings.BuffExpiringPulse,
            HpFormat = Settings.BossHpFormat,
            TickMs = () => (uint)Time.GetTicksMsec(),
            BlockingDialogOpen = () => PvpObserver != null || GuildTeamDialog != null,   // 0x4e96, 0x4ec4 (uiupperhpbar.cpp:293)
            OnSurvivalField = OnGlobalSurvivalField,
        };
        Settings.CombatOptionsChanged -= ApplyCombatOptions;
        Settings.CombatOptionsChanged += ApplyCombatOptions;
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.TargetBar = TargetBar;   // the field's npcs and players feed it
        targetBar = NewTargetBar();
        ui.AddChild(targetBar);
    }

    /// <summary>
    /// The kill counter (UIKillCount 0x4e51, uikillcount.cpp), run by its movie; the own PC's hit records feed it through the
    /// live session. ShowKillCountMin is the ctor's m_nMinShow (Client::Constants m_c1e0); the balloon is the own PC's
    /// ShowChatBalloon of GetStringCommonByKey (ShowKillCountBalloon, :186).
    /// </summary>
    void KillCounter(Control ui)
    {
        var tables = GameTables.Shared(assets.Packs, assets.Language);
        KillCount = new Ms2.Ui.Hud.KillCountController(Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("ShowKillCountMin", Ms2.Ui.Hud.KillCountController.DefaultMinShow))
        {
            Balloon = key =>
            {
                var speakers = Ms2Godot.World.NpcEmoticons.Live?.Speakers;
                if (speakers?.LocalPlayer() is { } me) speakers.ShowChatBalloon(me, tables.Common(key));
            },
        };
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.KillCount = KillCount;
        killCount = NewKillCount();
        ui.AddChild(killCount);
    }

    /// <summary>CUIService::FUN_141add0b0(0x4e51) / FUN_141add040(0x4e51) on UIKillCount (scenestategame.cpp:8231,
    /// uiservice.cpp:809): unloading hides it, lets its atlases go and detaches LiveSession.KillCount so kills during PlayArcade stay hidden.</summary>
    void KillCountLoaded(bool loaded)
    {
        if (!loaded)
        {
            KillCount?.Unload();
            if (Ms2Godot.Net.LiveSession.Instance is { } live && live.KillCount == KillCount) live.KillCount = null;
        }
        else if (Ms2Godot.Net.LiveSession.Instance is { } live && KillCount != null)
        {
            live.KillCount = KillCount;
        }
        if (killCount != null && IsInstanceValid(killCount)) killCount.Visible = loaded;
    }

    /// <summary>
    /// The action key's tooltip (UIActionTooltip 0x4e5c, uiactiontooltip.cpp), run by its movie; kept across relayouts. It
    /// reads the action key poll's current action from the field and the live session; the field asks for the refresh.
    /// </summary>
    void ActionTooltipPane(Control ui, ClientConstants constants)
    {
        int Code() => !observerActionKeysDisabled && GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents fc
            && Ms2Godot.Net.LiveSession.Instance is { } ls ? ls.ActionKeyCode(fc.CurrentAction) : ActionTooltipController.NoAction;
        ActionTooltip = new ActionTooltipController
        {
            HasPlayer = () => Ms2Godot.Net.LiveSession.Instance is { HasLocalPlayer: true },
            // Unk_ActionKeyManager::IsEnabled: off while the player observes (stateobserver.cpp:405, :425)
            Enabled = () => Ms2Godot.Net.LiveSession.Instance is not { } ls || ls.OwnCurStateIdNow != StateObserverController.StateId,
            Current = Code,
            Caption = ActionTooltipCaption,
            Title = () => Ms2Godot.Net.LiveSession.Instance is { } ls ? ls.ActionKeyTitle(Code()) : "",
            Target = () => Ms2Godot.Net.LiveSession.Instance is { } ls ? ls.ActionKeyTargetPoint(Code()) : null,
            Talking = () => GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents { Talk.Open: true },
            OwnState = () => Ms2Godot.Net.LiveSession.Instance is { } ls ? ls.OwnCurStateIdNow : 0,
            DialogOpen = ActionTooltipDialogOpen,
            Gamepad = () => KeyTable.GamepadInUse,
            Keys = () => hudModel?.Keys,
            Project = ProjectActionTarget,
            OffsetX = constants.Int(ActionTooltipController.OffsetXKey, ActionTooltipController.DefaultOffsetX),
            OffsetY = constants.Int(ActionTooltipController.OffsetYKey, ActionTooltipController.DefaultOffsetY),
        };
        actionTooltip = new MovieDialog(assets, ActionTooltip, NewModel(), ScreenMode.PixelSize(GetWindow()));
        ui.AddChild(actionTooltip);
    }

    /// <summary>
    /// FUN_1418b2140's IsDialogClosed(id) == 0 (uiactiontooltip.cpp:276, :287, :289): the image upload dialog (0x4e56) for
    /// action 0x10, the fitting doll window (0x4e77) for 0xe and the dungeon room window (0x4ebd) for the portal (0x13); open
    /// until the close ends, as IsDialogClosed reads it.
    /// </summary>
    bool ActionTooltipDialogOpen(int id) => id switch
    {
        Ms2.Ui.Hud.UgcManager.UploadDialogId => uploadDialog is { IsClosed: false },
        FittingDollDialogId => FittingDollOpen,
        DungeonRoomDialogId => DungeonRoomOpen,
        _ => false,
    };

    /// <summary>The current action's vfunc_6: the talk's from the field's talk (TalkAction keeps its npc there), the rest from
    /// the live session.</summary>
    string ActionTooltipCaption()
    {
        if (GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is not World.FieldContents fc
            || Ms2Godot.Net.LiveSession.Instance is not { } ls) return "";
        int code = ls.ActionKeyCode(fc.CurrentAction);
        return code == 0x14 ? fc.Talk?.TalkActionCaption(hudModel?.Tables) ?? "" : ls.ActionKeyCaption(code);
    }

    ulong camFrame = ulong.MaxValue; Camera3D camThisFrame;

    /// <summary>The field camera, fetched once per frame for every projection that asks (the quest markers, the guide arrow,
    /// the action and guild flag tooltips); its transform is read at each projection.</summary>
    Camera3D FrameCamera()
    {
        ulong f = Engine.GetProcessFrames();
        if (f != camFrame || camThisFrame == null || !IsInstanceValid(camThisFrame)) { camFrame = f; camThisFrame = GetViewport().GetCamera3D(); }
        return camThisFrame;
    }

    /// <summary>The tooltip's WorldToScreen: the camera's place of the field point at the movie's stage units, in whole
    /// twips; null behind the camera.</summary>
    (float X, float Y)? ProjectActionTarget(Vec3 at)
    {
        var c = FrameCamera();
        var godot = FieldBuilder.ToGodotPoint(at);
        if (c == null || c.IsPositionBehind(godot)) return null;
        var p = c.UnprojectPosition(godot);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0));
    }

    /// <summary>
    /// The cast gauge (UICastingBar, uicameraeditdialog.cpp:903), run by its movie; loaded with the game scene
    /// (FUN_141ada6f0, uiservice.cpp:818) and kept across relayouts.
    /// </summary>
    void CastingGauge(Control ui)
    {
        CastingBar = new Ms2.Ui.Hud.CastingBarController { UnloadMovie = UnloadCastingBar };
        castingBar = NewCastBar();
        ui.AddChild(castingBar);
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 of the cast gauge (FUN_1422dc080): its movie unloads when the game scene is left; the
    /// controller stays, so a later cast finds no movie and shows nothing.</summary>
    void UnloadCastingBar()
    {
        if (castingBar == null) return;
        var m = castingBar;
        castingBar = null;
        m.Host.Unload();
        m.QueueFree();          // no RemoveChild: it runs from _ExitTree, while the HUD's children are leaving
    }

    /// <summary>
    /// The guide event pane (UIGuideEvent, 0x4e53, uiguideeventarrow.cpp), run by its movie; loaded with the game scene
    /// (FUN_141ada6f0, uiservice.cpp:811) and kept across relayouts. The live session's guide reads it as its pane, so
    /// with it loaded an event can take a step (CGuideManager::UpdateEntities waits on the pane).
    /// </summary>
    void GuideEventPane(Control ui)
    {
        GuideEvent = new Ms2.Ui.Hud.GuideEventController
        {
            NowMs = () => (uint)Time.GetTicksMsec(),
            // FUN_1422b9ea0: the cut scene's sub scene holds the arrow loop effect
            SceneBusy = () => MovieLayerHost.Layers.InCutScene,
            // the summary's keyAction tags name the pad's binding with the pad option on (uiguideeventarrow.cpp:483-500)
            GamepadState = static () => KeyTable.GamepadInUse ? 1 : 0,
            Strings = Ms2.Ui.Guide.GuideStrings.Shared(assets.Packs, assets.Language),
            Log = s => GD.Print(s),
            // PlaySystemSound (table/systemsound.xml through the audio bank); the print is the no-bank fallback
            SystemSound = key => { if (FieldAudio.Instance?.PlayUi(key) != true) GD.Print($"guide: system sound {key} is not played"); },
            // CEffectService::PlayVoiceAt(voice, Point3::ZERO) (uiguideeventarrow.cpp:248-253, @0x14195bd90)
            PlayVoiceAt = static voice => World.NpcTalk.PlayVoiceAt(voice, Vector3.Zero),
            // the arrows' position sources (the client's singletons, uiguideeventarrow.cpp): the dialog registry, the
            // camera projection and the gates
            DialogOfName = FindGuideDialog,
            DialogOfId = FindGuideDialogOf,
            ArrowBlocked = GuidePopupOrBoxOpen,
            DialogArrowBlocked = GuideCinematicOrBox,
            TopDialogName = () => Ms2.Ui.Hud.DialogGates.TopEntity(MovieDialog.Live, 4)?.TypeName,
            ProjectWorld = ProjectGuideWorld,
            GameMenuChildPos = GameMenuChildPos,
            FoldedMenuPos = TouchFoldedMenuPos,
            FoldedMenuWords = TouchMenuWords,
            OpenMenuList = TouchOpenListBox,
            OneMenuArrow = TouchHudFolds,
            TargetAway = TouchGuideTargetAway,
            // folded alone, an unseen tip would still take the back key before the page does
            TipsWait = GuideWaits,
            // CKeyTable::FindQuickSlotBySkillAndItemUid over the session's key table (the kind 1 arrows)
            SkillQuickSlot = skill => hudModel.ServerKeys?.FindQuickSlotBySkillAndItemUid(skill, 0) ?? -1,
            TouchSlotPos = GuideTouchSlotPos,
            // the inventory's own state the kind 2-6 arrows ask
            InventoryOf = GuideInventoryOf,
            InventoryTabOf = GuideInventoryTabOf,
            // arrow kinds 7-12 (uiguideeventarrow.cpp:582-587): minimap marks, house mark, party camera, messenger, cube palette
            MinimapMarkerPos = GuideMinimapMarkerPos,
            HouseMarkPos = GuideHouseMarkPos,
            PartyCameraPos = GuidePartyCameraPos,
            MessengerFirstWindow = GuideMessengerFirstWindow,
            CubeTypeRowPos = GuideCubeTypeRowPos,
            // the arrow loop effect: CEffectService FUN_1411a49c0 of a target with no object (uiguideeventarrow.cpp:347-352)
            // and FUN_1411a6060 on the stop, through the field's effect service. The client's ids are global; a field's
            // service numbers its own from 1 again, so the stop goes only to the service the id came from (a field move
            // already dropped the effect, and the same number on the new field is another effect)
            PlayLoopEffect = name =>
            {
                var fx = Ms2Godot.Net.LiveSession.Instance?.FieldEffects;
                int handle = fx?.Spawn(name, Ms2.Formats.Model.Xform.Identity, false, 0) ?? 0;
                guideLoopEffect.Start(handle, fx);
                return handle;
            },
            StopLoopEffect = _ =>
            {
                var fx = Ms2Godot.Net.LiveSession.Instance?.FieldEffects;
                guideLoopEffect.Stop(fx, id => fx.FadeOut(id, 0));
            },
        };
        // UIGuideEvent loads its movie into CommonDepth layer 0x23 = GuideEvent (LoadSwf(0x23), uiguideeventarrow.cpp:102),
        // over the dialog layers (25, 26, 29) and the message box (34), under the system text (36), tooltip (37) and cursor
        // (39). Here that is its own canvas layer (UiCanvasOrder.GuideEvent) over the HUD, the talk, the dialogs, the message
        // box and the massive event, under the system lines and the tooltip; a movie in the HUD's layer drew under every dialog
        // added after it.
        // CommonDepth.PopupModal (34) for a story book opened over a modal box (the UGC terms guide's book, FUN_141900a90
        // uicommon.cpp:1370-1380): the same canvas layer value as the guide, added first, so it draws over the message box
        // and under the guide (35); Godot orders same-value canvas layers by tree order
        cartoonOverModalLayer = new CanvasLayer { Layer = GuideEventCanvasLayer, Offset = UiScale.MovieOrigin };
        MovieLayerHost.Bind(cartoonOverModalLayer, Ms2.Ui.CommonDepth.PopupModal);
        AddChild(cartoonOverModalLayer);
        guideEventLayer = new CanvasLayer { Layer = GuideEventCanvasLayer, Offset = UiScale.MovieOrigin };
        MovieLayerHost.Bind(guideEventLayer, Ms2.Ui.CommonDepth.GuideEvent);
        AddChild(guideEventLayer);
        // the HUD's model: the key table (the bindings a key token names, CKeyTable::GetActionKeyName, uiguideeventarrow.cpp:389-460)
        // and the own player's name (ReplaceValueWords); a model of its own had the empty key table, so each keyAction key drew blank
        guideEvent = new MovieDialog(assets, GuideEvent, hudModel, ScreenMode.PixelSize(GetWindow()));
        guideEventLayer.AddChild(guideEvent);
        if (Ms2Godot.Net.LiveSession.Instance is { } live)
        {
            live.GuidePane = GuideEvent;
            if (guideDialogLookup == null)
            {
                Func<string, Ms2.Ui.Guide.GuideDialog> open = FindGuideDialog;      // the one delegate each lookup passes on
                guideDialogLookup = name => Ms2.Ui.Guide.GuideDialogLookup.Resolve(name, open);
            }
            live.FindDialogOf = guideDialogLookup;      // the guide's dialog conditions over the HUD's dialogs
            live.OpenDialogById = OpenGuideDialogById;
            live.StateSkillPet = StateSkillPet;
            live.OpenDialogByName = OpenGuideDialogByName;
            live.SetVisibleUiOf -= ApplySetVisibleUi;
            live.SetVisibleUiOf += ApplySetVisibleUi;
            sinks.Own(v => live.OwnSkillStateRunsOf = v, () => live.OwnSkillStateRunsOf, (Func<bool>)OwnSkillStateRuns);      // the guide's state id while the own cast runs (this HUD)
            live.GuideKeysOf = () => hudModel?.Keys;           // the guide's key conditions (this HUD's key table, which HudModel replaces)
            live.GuideKeyDownOf = GuideKeyDown;
            live.GuideHud = this;                              // the guide's tab, menu and home reads over this HUD
            // the room table read here at the field's HUD build, on the main thread: no parse on the packet path
            var rooms = hudModel.Tables.DungeonRooms;
            live.DungeonRoomOf = rooms.GetRoom;
            live.LimitAchieveName = id => AchieveTextsFor(live.Achieves).Name(id);                       // the enter limit notices (FieldEntrance result 2)
            live.LimitEffectName = id => hudModel.Tables.AdditionalDescription(id, 1, "name") ?? "";
        }
    }

    Func<string, Ms2.Ui.Guide.GuideDialog> guideDialogLookup;     // built once: a guide tick's lookup allocates no delegate

    List<string> ApplySetVisibleUi(int state, string names) =>
        Ms2.Ui.Hud.TriggerVisibleUi.Apply(state, names, MovieDialog.Live, ChatLog);

    /// <summary>
    /// The open-dialog lookup the guide's arrows use (GuideUIById / GuideUIByName, uiguideeventarrow.cpp:629-657) and its
    /// conditions build on (GuideDialogLookup.Resolve adds the client's closed dialogs): the open movies' controllers by
    /// their type name, read from the movie registry (no walk of the HUD's nodes: the arrows ask this every frame), each
    /// as its one kept guide wrapper. The HUD holds one movie per dialog, as the client holds one dialog object per UI class, and
    /// its always-on movies (the game menu, the minimap, the main player info) answer like the client's.
    /// </summary>
    public Ms2.Ui.Guide.GuideDialog FindGuideDialog(string name) =>
        Ms2.Ui.Guide.GuideControllerDialog.Of(Ms2.Ui.Hud.DialogGates.FindOpen(MovieDialog.Live, name));

    /// <summary>
    /// FUN_141274f80 (unit_141274d10_uihelpers.cpp:181-191): CUIService::FUN_141adcbb0's any-shown-window gate first —
    /// an open dialog that is not an always-on one (the movie registry's list; the group messenger browser and the
    /// ad push the client adds are not in this HUD) — then a popup menu or a shown message box.
    /// </summary>
    bool GuidePopupOrBoxOpen() =>
        Ms2.Ui.Hud.DialogGates.AnyDialogShown(MovieDialog.Live)
        || (popupMenu != null && !popupMenu.IsClosed) || MessageBoxLayer.Instance?.Shown == true || PhoneWindows.HasScreen;

    /// <summary>
    /// CUIService::FindObject(id) as the guide's arrows use it (Unk_BreakDialog&lt;UIInventoryDialog&gt;(0x4e2d),
    /// uiguideeventarrow.cpp:719): the id's type name. The other ids the guide's tables name this way come with the
    /// arrow kinds that ask them (the minimap's marks, the party camera, the messenger, the cube palette).
    /// </summary>
    public Ms2.Ui.Guide.GuideDialog FindGuideDialogOf(int id)
    {
        if (id == 0x4f2d)
            return FindGuideDialog("SkillBookTreeDialog_jobchange01") ?? FindGuideDialog("SkillBookTreeDialog");
        return Ms2.Ui.Guide.GuideDialogNames.ById.TryGetValue(id, out var name) ? FindGuideDialog(name) : null;
    }

    /// <summary>
    /// The inventory the item arrows ask (UIInventoryDialog: GetItemsInCategory(GetSelectedTab) with each item's
    /// slot and what IsItemMatchingKind matches on, and the movie's scroll page, GetScrollPosition
    /// uiinventorydialog.cpp:1125). Null while the inventory is closed, as the client's dialog lookup fails then.
    /// The list and the record are reused across calls — the pane asks on the main thread once per frame an arrow
    /// is up and reads the answer at once, so no caller holds or re-enters between a fill and its read, and a
    /// steady frame allocates nothing.
    /// </summary>
    Ms2.Ui.Guide.GuideInventory GuideInventoryOf()
    {
        var inv = inventory;
        if (inv == null || inventoryMovie == null || inv.IsClosed) return null;
        long now = Ms2Godot.Net.LiveSession.Instance?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        guideItems.Clear();
        foreach (var cell in inv.View.Cells(inv.View.Tab))          // the tab's cells by slot, the client's array order
        {
            if (cell.Empty) continue;
            var it = inv.View.FindByUid(cell.Uid);
            if (it == null) continue;
            var d = hudModel.Tables.Items.Get(it.Id);
            guideItems.Add(new Ms2.Ui.Guide.GuideInventoryItem(it.InventorySlot, it.Id, d?.Type ?? 0, d?.IconCode ?? 0,
                d?.HasCubeTextureMesh ?? false, it is { HasUgc: true, Ugc.Uid: not 0 },
                !(it.ExpiryTime > 0 && it.ExpiryTime <= now)));      // FUN_140528980: not expired
        }
        guideInventory.Items = guideItems;
        if (NativeBag is { } bag) { guideInventory.ScrollPage = bag.FirstRow; return guideInventory; }
        var host = inventoryMovie.Host;
        var list = host.Child("m_itemBagEx");
        guideInventory.ScrollPage = list == null ? 0 : (int)Rt.ToNumber(host.Get(list, "scrollPosition"));
        return guideInventory;
    }

    /// <summary>The reused list and record of <see cref="GuideInventoryOf"/> (cleared and refilled per call).</summary>
    readonly List<Ms2.Ui.Guide.GuideInventoryItem> guideItems = new();
    readonly Ms2.Ui.Guide.GuideInventory guideInventory = new() { Items = System.Array.Empty<Ms2.Ui.Guide.GuideInventoryItem>() };

    /// <summary>
    /// The inventory tab bar's and its button's places of a name (GetTabBar + FindTabIndexByName +
    /// GetButtonAt, uiguideeventarrow.cpp:755-778): the bar is the movie's m_tab, the name's index the tab list's
    /// (uiinventorydialog.cpp:1305 — the client's m_1f0 pairs). Null while the inventory is closed or the name is no
    /// tab of it.
    /// </summary>
    (double TabsX, double TabsY, double ButtonX, double ButtonY)? GuideInventoryTabOf(string name)
    {
        var inv = inventory;
        if (inv == null || inventoryMovie == null || inv.IsClosed) return null;
        int index = -1;
        for (int i = 0; i < inv.Tabs.Count; i++)
            if (string.Equals(inv.Tabs[i].Name, name, StringComparison.Ordinal)) { index = i; break; }
        if (index < 0) return null;
        if (NativeBag != null) return (Ms2.Ui.Hud.BagWindow.TabX, Ms2.Ui.Hud.BagWindow.TabY, 0, index * Ms2.Ui.Hud.BagWindow.TabStep);
        var host = inventoryMovie.Host;
        var bar = host.Child("m_tab");
        if (bar == null) return null;
        var button = host.Invoke(bar, "getButtonAt", index);
        if (button == null || Rt.IsNullish(button)) return null;
        return (Rt.ToNumber(host.Get(bar, "x")), Rt.ToNumber(host.Get(bar, "y")),
            Rt.ToNumber(host.Get(button, "x")), Rt.ToNumber(host.Get(button, "y")));
    }

    /// <summary>UIGuideEventArrowDialog::vfunc_2's gates (uiguideeventarrow.cpp:569-575): the cinematic sub scene or a
    /// shown message box.</summary>
    bool GuideCinematicOrBox() =>
        Ms2Godot.Net.LiveSession.Instance?.Guide?.World.SubSceneId == 0x6200041 || MessageBoxLayer.Instance?.Shown == true || PhoneWindows.HasScreen;

    /// <summary>
    /// UIGuideEventArrow::vfunc_2's projection (@0x14195dee0): the camera's place of the point (FUN_140af0700) at the
    /// movie's stage units (the client's projection times the UI scale), its y shifted by FUN_1412762d0; null when the
    /// point is behind the camera. The guide's field points are the client's (x, y, z); Godot's are (x, -z, y).
    /// </summary>
    (double X, double Y)? ProjectGuideWorld(System.Numerics.Vector3 pos)
    {
        var c = FrameCamera();
        var godot = new Vector3(pos.X, pos.Z, -pos.Y);
        if (c == null || c.IsPositionBehind(godot)) return null;
        var p = c.UnprojectPosition(godot);
        var f = GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        return (p.X / u, p.Y / u + PlayerNameTag.PitchShift(f, godot));
    }

    /// <summary>
    /// GetGameMenuPathPosition's remap (uiguideeventarrow.cpp:911-929): the game menu's own moved-entry step — the
    /// menu's set is the game one (EGameMenuSet 0; the game pad menu set is not switched here).
    /// </summary>
    Ms2.Ui.Guide.GuideMenuMoved? GameMenuChildPos(string element, Ms2.Ui.Guide.GuideNode clip) =>
        Ms2.Ui.Hud.GameMenuController.MenuChildPos(gameMenu?.Table, element, clip);

    /// <summary>A canvas of its own at <paramref name="layer"/> holding one movie slot, at the movies' origin, taking no mouse.</summary>
    void SlotCanvas(string name, int layer, Control slot)
    {
        var canvas = new CanvasLayer { Name = name, Layer = layer, Offset = UiScale.MovieOrigin };
        AddChild(canvas);
        var holder = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        holder.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        canvas.AddChild(holder);
        holder.AddChild(slot);
    }

    /// <summary>
    /// The system lines (UISystemText, uisystemtext.cpp), run by their movie; kept across relayouts, placed under the target
    /// HP bar (vfunc_43). A message shown before the movie is loaded is parked and shown at OnLoadComplete. The controller
    /// lives with the scene; a field move unloads its movie and loads it again (<see cref="WorldUnLoadComplete"/>,
    /// <see cref="WorldLoadComplete"/>), and the slot keeps its place among the HUD movies meanwhile.
    /// </summary>
    void SystemTextLines(Control ui)
    {
        // in their movies' layers (m_2c = 0x24, uisystemtext.cpp:140; 0x26, uitoplayernotify.cpp:39), over every dialog of the
        // HUD's stage (a Scene layer game board, a window), and over the talk (28), the cut scene movie (33), the message box
        // (34) and the guide (35), which the client draws under them and which the talk and cut scene scenes keep showing
        // (FUN_141ada6f0, uiservice.cpp:834-848): their own canvas over those (UiCanvasOrder.SystemText). The top layer notice
        // (38) is over the tooltip (37) too, so it takes a canvas of its own over the tooltip's (UiCanvasOrder.TopLayerNotify)
        systemTextSlot = new DepthSlot { Name = "uisystemtext", Layer = Ms2.Ui.CommonDepth.SystemText, MouseFilter = Control.MouseFilterEnum.Ignore };
        SlotCanvas("SystemTextLayer", UiCanvasOrder.SystemText, systemTextSlot);
        topLayerSlot = new DepthSlot { Name = "uitoplayernotify", Layer = Ms2.Ui.CommonDepth.TopLayerNotify, MouseFilter = Control.MouseFilterEnum.Ignore };
        SlotCanvas("TopLayerNotifyLayer", UiCanvasOrder.TopLayerNotify, topLayerSlot);
        TopLayer ??= new Ms2.Ui.Hud.TopLayerNotifyController { LoadMovie = LoadTopLayer, UnloadMovie = UnloadTopLayer };
        CommunityPopupSlot(ui);
        if (SystemText != null) return;     // unloaded by a field move: loaded again at the new field's load complete
        SystemText = new Ms2.Ui.Hud.SystemTextController
        {
            UpperHpBar = TargetBar,
            TickMs = () => (uint)Time.GetTicksMsec(),
            IsClassicBanners = () => Settings.ClassicSystemBanners,
            SaidByWindow = text => SayInPhoneShop(text) || SayInPhoneTrade(text) || SayInPhonePartySearch(text),
        };
        SystemText.SystemSound += Ms2.Ui.UiSound.PlayName;   // PlaySystemSound (the emergency line's "emergency_notice")
        SystemText.MessageShown += GameTts.SpeakNotice;      // opt-in accessibility TTS across all system notice paths
        LoadSystemText();
        // OnBadgeEquip mode 4 (scenestategame.cpp:11075): the gem error's system notice, whatever window is open
        if (Ms2Godot.Net.LiveSession.Instance is { } live)
        {
            Action<short> onGemError = e => SystemNotice(Ms2.Ui.Hud.MyInfoController.GemEquipErrorKey(e, hudModel.IsFeatureEnabled(0x4a)));
            live.GemEquipError += onGemError;
            // OnCheckCharNameResult (scenestategame.cpp:4698): the name change's used-name box or its confirm
            Action<Ms2.Net.Packets.CheckCharNameResult> onCharName = r =>
            {
                var box = Ms2.Ui.CharNameChange.ResultBox(r.Used, r.ItemUid, r.Name, hudModel.ShownSelfName, hudModel.Tables.Common);
                if (box == null) return;
                if (!r.Used) Ms2.Ui.Hud.MessageBoxQueue.Next();     // FUN_14151f200
                Ms2.Ui.Hud.MessageBoxQueue.Show(box);
            };
            live.CharNameChecked += onCharName;
            // the own magic guide's remove (OnGuideObject mode 1): RemoveCasterModels(tag, 1, 1) on the own magics
            Action<long> onCasterRemoved = tag => ownTagMagics.RemoveCaster(tag);
            live.MagicCasterRemoved += onCasterRemoved;
            live.OwnServerMagics += OnOwnServerMagics;
            // OnUgc (@0x1418897f0) modes 0, 2 and 4: FUN_14188f450 (the upload error), OnUploadAccepted, CheckUploadResponse then FUN_141883860
            Action<Ms2.Net.Packets.UgcMessage> onUgcAnswer = m =>
            {
                if (m is Ms2.Net.Packets.UgcUploadAccepted a) Ugc().OnUploadAccepted(a.Kind, a.Uid, a.Name);
                else if (m is Ms2.Net.Packets.UgcUploadPath p) Ugc().OnUploadPath(p.Kind, p.Uid, p.Path);
                else if (m is Ms2.Net.Packets.UgcUploadError e) Ugc().OnUploadError(e.Kind, e.Error);
            };
            Action<Ms2.Net.Packets.ResponseCubeBlueprintUpload> onBlueprintCreated = bp =>
                Ugc().OnBlueprintCreated(bp.Ok, bp.ItemUid, bp.Blueprint);
            Action<Ms2.Net.Packets.UgcMessage> onUgcBanner = m => Ugc().ApplyBannerPacket(m);
            Action<int, int> onOpenBanner = (bannerId, fieldId) => OpenUgcBanner(bannerId, fieldId);
            Action<long, long> onVersionTime = (serverTime, bonus) => upperHudSide?.SetVersionText(serverTime, bonus);
            Action onServerLeft = () => ugc?.OnServerLeft();
            live.ServerLeft += onServerLeft;
            live.UgcUploadAnswer += onUgcAnswer;
            live.BlueprintUploadCreated += onBlueprintCreated;
            live.UgcBannerMessage += onUgcBanner;
            live.OpenUgcBannerRequested += onOpenBanner;
            live.VersionTimeReceived += onVersionTime;
            unwatchGemErrors = () => { live.GemEquipError -= onGemError; live.CharNameChecked -= onCharName; live.MagicCasterRemoved -= onCasterRemoved; live.OwnServerMagics -= OnOwnServerMagics; live.ServerLeft -= onServerLeft; live.UgcUploadAnswer -= onUgcAnswer; live.BlueprintUploadCreated -= onBlueprintCreated; live.UgcBannerMessage -= onUgcBanner; live.OpenUgcBannerRequested -= onOpenBanner; live.VersionTimeReceived -= onVersionTime; };
            Notices = NewNotices(live);
            live.StringUpdates.Attach(hudModel.Tables);
            live.CustomTriggerStrings.Attach(hudModel.Tables.TriggerStrings,
                t => hudModel.Tables.ServerText(hudModel.Tables.GameEventStrings, t, hudModel.ShownSelfName));
            Action<Ms2.Net.Packets.NoticeMessage> onNotice = Notices.OnNotice;
            live.Notice += onNotice;
            live.ShowEntryNotices();
            unwatchNotices = () => { live.Notice -= onNotice; live.ShutdownNotices.Notice = null; };
            WireUserChat(live);
            liveHome = live;
            live.HomeOptions = HomeOptionData;
            live.HomeInfoApplied += OnHomeInfoApplied;
            live.SaveSlotsUpdated += OnSaveSlotsUpdated;
            BindCubeBill(live);
            BindHomeInfo(live);
            BindRealEstate(live);
            OpenHomeMenuOnEntry();
            OpenHomeInfoOnEntry();
            OpenHomeResizeOnEntry();
            Action<Ms2.Net.Packets.ChatMessage, Func<Ms2.Net.Packets.WeddingChatHall>> onChat = ChatLog.OnUserChat;
            live.UserChat += onChat;
            Action<Ms2.Net.Packets.ChatItemLinks> onLinks = ChatLog.OnItemLinks;
            live.UserChatItemLink += onLinks;
            Action<Ms2.Net.Packets.MessengerBrowserStamp> onStamp = ChatLog.OnStamp;
            live.MessengerBrowserStamped += onStamp;
            live.OwnPcRemoved += ChatLog.OwnPcRemoved;
            WatchCommunityPopup(live);
            var unwireSuperChat = WireSuperChat(live);
            unwatchChat = () => { live.UserChat -= onChat; live.UserChatItemLink -= onLinks; live.MessengerBrowserStamped -= onStamp; live.OwnPcRemoved -= ChatLog.OwnPcRemoved; ChatLog.SendPacket = null; ChatLog.SendSticker = null; ChatLog.ChatBalloon = null; ChatLog.OpenUserMenu = null; ChatLog.MoveToHome = null; ChatLog.OpenCashBill = null; ChatLog.SearchMeratMarket = null; ChatLog.SendEnvelopeOpen = null; ChatLog.Wedding = null; ChatLog.WeddingFacts = null; ChatLog.EnterWeddingHall = null; ChatLog.BindClubs(null); ChatLog.BindGuild(null); ChatLog.UrlFilterShutdown = () => false; unwireSuperChat(); };
        }
    }
    Action unwatchGemErrors, unwatchNotices, unwatchChat;
    Control systemTextSlot;                 // the system lines' place among the HUD movies
    Control topLayerSlot;                   // the top layer announce's place among the HUD movies
    MovieDialog topLayer;                   // uitoplayernotify, loaded only while a message is up

    /// <summary>The top layer announce (UITopLayerNotify 0x4ef5): a notice of kind 4 with flags 0x200.</summary>
    public Ms2.Ui.Hud.TopLayerNotifyController TopLayer { get; private set; }
    /// <summary>The top layer announce's movie is loaded (a message is up); for the live run.</summary>
    public bool TopLayerUp => topLayer != null && TopLayer?.Host?.Entity != null;

    /// <summary>UIHeadUpDisplay::vfunc_2 for the top layer announce: its movie loads; OnLoadComplete shows the kept message.</summary>
    void LoadTopLayer()
    {
        if (topLayer != null || topLayerSlot == null || !IsInstanceValid(topLayerSlot)) return;
        topLayer = new MovieDialog(assets, TopLayer, NewModel(), ScreenMode.PixelSize(GetWindow()));
        topLayerSlot.AddChild(topLayer);
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 for the top layer announce (its onHideMessage): the movie unloads.</summary>
    void UnloadTopLayer()
    {
        if (topLayer == null) return;
        var m = topLayer;
        topLayer = null;
        m.Host.Unload();
        m.GetParent()?.RemoveChild(m);
        m.QueueFree();
    }

    /// <summary>UISystemText::vfunc_2 (via UIHeadUpDisplay): its movie loads; OnLoadComplete replays a parked line.</summary>
    void LoadSystemText()
    {
        systemText = new MovieDialog(assets, SystemText, NewModel(hudModel), ScreenMode.PixelSize(GetWindow()));   // $MyPCName reads the local player
        systemTextSlot.AddChild(systemText);
    }

    /// <summary>
    /// The shared log's sinks for a user's chat line (UIMessengerBrowser::vfunc_84): ShowSystemNotice through this HUD's system
    /// text (@0x1412751f0: nothing without it; with bLog also the chat copy of kind 0x14), the local character id, the
    /// features and the server time. The sinks left null are the windows and managers not ported (see the browser's).
    /// </summary>
    void WireUserChat(Ms2Godot.Net.LiveSession live)
    {
        ChatLog.ShowSystemNotice = (text, type, log) =>
        {
            if (SystemText == null) return;
            SystemText.ShowMessage(text, type, 0);
            if (log) ChatLog.AddSystemLine(text, Ms2.Ui.Hud.TalkKind.SystemNotice);
        };
        live.ShutdownNotices.Notice = (text, type) => ChatLog.ShowSystemNotice?.Invoke(text, type, true);
        ChatLog.SystemSound = Ms2.Ui.UiSound.PlayName;      // PlaySystemSound (a whisper's, a megaphone's)
        ChatLog.FieldStringNotice = () => SmartPushNotices.ShowLackMeratAsk();   // a type 0xd / 0xe line of string id 0x35: CUIService::FUN_141add1f0
        ChatLog.DateText = unix => Ms2.Ui.MailTexts.DateString(unix, ClientLanguageIndex());   // FUN_14083bdc0 with the client language (a wedding line's time)
        ChatLog.LocalCharacterId = () => live.CharacterId;
        ChatLog.AchieveTooltip = (id, grade) =>       // a trophy link's tooltip (SetAchieveTooltip over the session's trophies)
        {
            var tip = AchieveTextsFor(live.Achieves).Tooltip(id, grade);
            if (Ms2Godot.Net.LiveSession.LiveCheck)
                GD.Print($"live: achieve link tooltip {id} grade {grade}: {(tip == null ? "none" : $"{tip["title"]} | {tip["desc"]} | {tip["reward"]} | {(tip.TryGetValue("state", out var st) ? st : "-")}")}");
            return tip;
        };
        ChatLog.FieldChatLimited = () => live.FieldHasLimitContent(0x100);     // the field data's HasLimitContent(0x100)
        ChatLog.SurvivalField = () => live.GlobalSurvivalKind;
        ChatLog.OutOfGame = () => live.Me.Dead || SurvivalLocalObserving();
        // ShowChatBalloon (:2940): the line over its speaker, through the live field's balloon layer
        ChatLog.ChatBalloon = (name, text, type) => Ms2Godot.World.NpcEmoticons.Live?.Speakers?.Show(name, text, type);
        ChatLog.ServerTime = () => live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        ChatLog.SendPacket = chat =>
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"chat: send kind {chat.Kind} ({chat.Message.Length} chars)");
            live.SendChat(chat);
            if (GameMakerOpen) gameMaker.ChatSent(chat.Message);
        };
        ChatLog.SendSticker = sticker =>       // the chat window's emoticon sends (ChatSticker 0xB7)
        {
            GD.Print($"chat: sticker mode {sticker.Mode} id {sticker.EmoticonId}");
            live.SendChat(sticker);
        };
        ChatLog.IsInParty = () => live.Party.IsInParty;
        ChatLog.BindClubs(live.Clubs);
        ChatLog.BindGuild(live.Guilds);
        ChatLog.UrlFilterShutdown = () => live.ContentShutdown.IsShutdown(0x3a);
        ChatLog.OpenUserMenu = (x, y, account, character, name, history) =>
            EnsurePopupMenu().OpenForChatUser(x, y, account, character, name, history, hudModel.HasLocalPlayer ? hudModel.Player : null,
                ChatLog.CopyEnabled ? ChatLog.LastMenuLineText : null);
        ChatLog.MoveToHome = RequestChatHomeVisit;
        ChatLog.Wedding = live.Wedding;
        ChatLog.WeddingFacts = BuildHomeVisitState;
        ChatLog.EnterWeddingHall = WeddingEnterHall;
        ChatLog.OpenCashBill = OpenChatCashBill;
        ChatLog.SearchMeratMarket = SearchMeratMarketByKey;
        ChatLog.SendEnvelopeOpen = p => live.SendItemBillboard(p);
        live.MasteryTable = hudModel.Tables.MasteryRecipes;   // OnMastery's grade of an exp value
        // FUN_140d2e2b0's held containers: the bag (g_143ab2a90.FindItemByUid)
        ChatLog.FindHeldItem = uid => live.Inventory?.FindByUid(uid) is { } e ? Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) : null;
        // UIItemEnchantDialog's model: the UI item of a uid and the limit table's CanEnchant (needed by the 0x97 results).
        live.EnchantBook.Find = uid => Ms2.Ui.Hud.ItemEnchantDialogController.FindHeld(uid, live.Items.Get, live.Me.Equips, hudModel.Tables.Items);   // inventory or worn (FUN_1419be700)
        live.EnchantBook.FindInInventory = uid => Ms2.Ui.Hud.ItemEnchantDialogController.FindHeld(uid, live.Items.Get, null, hudModel.Tables.Items);   // the protectors: the inventory only (FindItemByUid, uiitemenchantdialog.cpp:982)
        live.EnchantBook.CanEnchantItem = hudModel.Tables.ItemOptions.CanEnchant;
        live.EnchantBook.IsDamaged = item => Ms2.Ui.Items.ItemOptionReader.IsDamaged(item.Record, hudModel);
        live.EnchantBook.NoticeWithoutWindow = EnchantNotice;
        BindTalkDialogs(live);
        BindPetWindows(live);
        ChatLog.CommandHooks.ChatLine = ChatLog.AddSystemLine;
        ChatLog.CommandHooks.GmLevel = ChatLog.GmLevel;
        ChatLog.CommandHooks.CopyDebugInfo = CopyDebugInfo;   // the tester command /debuginfo (HudScene.DebugInfo.cs)
        ChatLog.CommandHooks.ShowPopupText = (text, url) => CommunityPopup?.Show(text, url);   // ShowPopupText (usercommandcli.cpp:2100)
        ChatLog.CommandHooks.ResetUgcTerms = () =>   // ResetOpenedUgcTerms (usercommandcli.cpp:1949-1953)
        {
            MeratMarketDialog?.ResetUgcTermsAgreed();
            ugcTermsAgreed = false;   // UIGameMenuDialog::ResetUgcTermsAgreed: m_bFlag258 = false
        };
        BindChatCommands(live);
        ChatLog.CommandHooks.Unported = (name, args) =>
        {
            GD.Print($"chat: the user command {name} is not ported");
            return 1;
        };
    }

    /// <summary>RegisterChat's functions (UserCommands): the web browser, the guild manager and dialog, the party manager, the
    /// sends, and the channel the server list dialog knows.</summary>
    void BindChatCommands(Ms2Godot.Net.LiveSession live)
    {
        var h = ChatLog.CommandHooks;
        h.Navigate = WebBrowser.Navigate;                                     // FindWebBrowser(0x4e6a)->Navigate(url, true)
        h.SetNotice = text => upperHudSide?.SetNotice(text);                  // UIUpperHudDialog 0x4ebe SetNotice
        h.SetNoticeSpeed = speed => upperHudSide?.SetNoticeSpeed(speed);      // UIUpperHudDialog 0x4ebe SetNoticeSpeed
        h.GuildInvite = name => GuildState().Invite(name);                   // CGuildManager FUN_1413b71c0
        h.ConfirmLeaveGuild = () => EnsureGuildDialog().ConfirmLeave();   // ShowMessageBox(BlockFormat(0x3e0), 1, the guild dialog, "leaveGuild")
        h.HasPlayer = () => hudModel.HasLocalPlayer;
        h.HideAndSeekSide = () => live.OwnHideAndSeek?.Team ?? 0;
        h.IsPartyLeader = () => live.Party.IsLeader(live.CharacterId);
        h.PlaySound = Ms2.Ui.UiSound.PlayName;
        h.SystemNotice = text => ChatLog.ShowSystemNotice?.Invoke(text, 1, true);
        h.Send = live.SendUserCommand;
        h.SendChat = text => ChatLog.SendUserChat(new Ms2.Net.Packets.UserChatRequest(0, text, "", 0));   // FUN_141276f80, CommandChat kind 0
        h.NoServerChannel = () => live.NoServerChannel;
        h.CurrentChannel = () => live.CurrentChannel;
        h.ChannelCount = () => live.ChannelTabs.Count;   // UIServerListDialog::GetChannelCount: the game scene's dialog always exists here
    }

    /// <summary>OnNotice (0x71)'s routing; its sinks are this HUD's system text, the shared chat log and the box queue.</summary>
    public Ms2.Ui.Hud.NoticeController Notices { get; private set; }

    Ms2.Ui.Hud.NoticeController NewNotices(Ms2Godot.Net.LiveSession live)
    {
        string lang = (assets.Language ?? "").ToUpperInvariant();
        return new Ms2.Ui.Hud.NoticeController
        {
            Tables = hudModel.Tables,
            Trigger = hudModel.Tables.TriggerStrings,
            ReplaceValueWords = t => hudModel.Tables.ReservedWords.ReplaceValueWords(t, hudModel.ShownSelfName),
            Language = lang,                    // DAT_143ab0250: "KR", or SetLanguage (localepath.cpp:577) for "-language"
            ServerTime = () => live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ShowMessage = (t, type, option) => SystemText?.ShowMessage(t, type, option),
            ChatLine = ChatLog.AddSystemLine,
            TopLayerNotify = (t, value) => TopLayer?.ShowMessage(t, value),
            ServerStringKey = live.GameProfile.IsGms2 ? Ms2.Formats.Text.Gms2CommonStringIds.Key : Ms2.Formats.Text.CommonStringIds.Key,
            MessageBox = (t, tag) => MessageBoxQueue.ShowMessageBox(t, 0, null, tag),
            SystemSound = Ms2.Ui.UiSound.PlayName,
            ForcedQuit = () => { live.SendRequestQuitAndDisconnect(); live.ReturnToLoginScene(); },
            // FUN_140d86260()->vfunc_58(0x289, 0) is an empty no-op in both CClientPlatformBase::vfunc_58
            // (ms2clientplatformbase.cpp:425) and CClientPlatformTencent::vfunc_58 (ms2clientplatformtencent.cpp:352).
            MaintenanceExit = () => { },
        };
    }

    /// <summary>
    /// UIDialog::vfunc_73's guide and tutorial test (uidialog.cpp:668), run by vfunc_65 before a closed dialog opens: while a
    /// running guide event holds the dialog of the type name shut, or while the field has tutorialType != 0 and the dialog
    /// cleared m_168 (<see cref="Ms2.Ui.Guide.GuideManager.RefusesDialogOpen"/>), the open is refused with notice 2187
    /// (FUN_141275260(0x88b, 1, 1)).
    /// </summary>
    bool GuideRefusesOpen(string typeName)
    {
        if (!Ms2.Ui.Guide.GuideManager.RefusesDialogOpen(typeName, FieldHasTutorial())) return false;
        SystemNotice(Ms2.Ui.Guide.GuideManager.DialogLimitNotice);
        return true;
    }

    int systemNotices; string lastSystemNotice;

    /// <summary>Harness: the system notices shown so far and the last one's text.</summary>
    public (int Count, string Last) SystemNoticesScripted => (systemNotices, lastSystemNotice);

    /// <summary>Harness: the key's cast read (<see cref="KeyRequest"/>, no cast sent) as <c>(0 none / 1 refused / 2 a skill, notices it showed)</c>.</summary>
    public (int Read, int Notices) KeyReadScripted(int dik)
    {
        int n0 = systemNotices;
        int read = KeyRequest(dik, out _);
        return (read, systemNotices - n0);
    }

    /// <summary>Harness: every key binding of the key table (empty before the table loads).</summary>
    public System.Collections.Generic.List<Ms2.Net.Packets.KeyBinding> KeyBindingsScripted() => hudModel?.Keys?.SnapshotBindings() ?? new();

    /// <summary>Harness: binds a key in the key table (no save, no send).</summary>
    public bool KeyBindScripted(int dik, int type, long code, int slot, int priority) => hudModel?.Keys?.SetBinding(dik, type, code, slot, priority) == true;

    /// <summary>Harness: the quick slot bar as the client has it: page, lock, skill set and the entries the slots show.</summary>
    public string QuickBarLine()
    {
        if (playerInfo == null || hudModel?.ServerKeys is not { } t) return "no bar";
        var shown = System.Linq.Enumerable.Range(0, Ms2.Ui.Hud.MainPlayerInfoController.SlotCount).Select(i => (i, playerInfo.ShownEntry(i)))
            .Where(x => x.Item2 != default).Select(x => $"{x.i}:{(x.Item2.SkillId != 0 ? x.Item2.SkillId : x.Item2.ItemId)}");
        return $"page {t.CurrentPage} of {t.PageCount}, locked {t.Locked}, set {hudModel.SkillSets.Current?.Id ?? 0}, slots [{string.Join(" ", shown)}]";
    }

    /// <summary>
    /// FUN_141275260 (unit_141274d10_uihelpers.cpp:265): the common string of the id through ShowSystemNotice(text, 1, true)
    /// (@0x1412751f0), which is UISystemText::ShowMessage(text, 1, 0), the red warning line, and with bLog the same text as
    /// a chat line of kind 0x14 (FUN_1412751b0); nothing without the system text, nor for an empty string.
    /// </summary>
    void SystemNotice(string key)
    {
        string text = hudModel.Tables.Common(key);
        if (string.IsNullOrEmpty(text) || SystemText == null) return;
        systemNotices++; lastSystemNotice = text;
        SystemText.ShowMessage(text, Ms2.Ui.Hud.SystemTextController.Warning, 0);
        ChatLog.AddSystemLine(text, Ms2.Ui.Hud.TalkKind.SystemNotice);
    }

    // ---- minimap: uiminimapdialog run by its own ActionScript, UIMinimapDialog's C++ side as MinimapController ----------

    DepthSlot minimapSlot;                  // the minimap's place among the HUD movies
    MovieDialog minimap;
    Ms2.Ui.Hud.MinimapController minimapSide;
    bool minimapOpened;                     // tried once per field; a home field suppresses the minimap without retrying each frame

    void Minimap(Control ui) => ui.AddChild(minimapSlot = new DepthSlot { Name = "uiminimapdialog", Layer = Ms2.Ui.CommonDepth.Dialog, MouseFilter = Control.MouseFilterEnum.Ignore });

    /// <summary>
    /// The minimap opens once the field's contents exist (the client opens it on field entry, after the load): the field's
    /// minimap image and camera (mapxblock/&lt;xblock&gt;.xml &lt;minimap&gt;), the marks BuildEntities sends (uiminimapentity.cpp:2900:
    /// the npcs, then the portals, the taxi, the named interact objects and the map objects), and the local player.
    /// </summary>
    string cachedTutorialXBlock;
    bool cachedFieldHasTutorial;

    /// <summary>WorldService::HasTutorial (worldservice_1.cpp:5448): the field's tutorialType is not 0 (cached per xblock).</summary>
    bool FieldHasTutorial()
    {
        if (string.Equals(cachedTutorialXBlock, xblock, StringComparison.OrdinalIgnoreCase)) return cachedFieldHasTutorial;
        cachedTutorialXBlock = xblock;
        try { return cachedFieldHasTutorial = FieldData.FindByXBlock(assets.Packs, xblock)?.HasTutorialType ?? false; }
        catch (Exception e) { GD.PushWarning("field data: " + e.Message); return cachedFieldHasTutorial = false; }
    }

    void OpenMinimap(World.FieldContents fc)
    {
        minimapOpened = true;
        var live = Ms2Godot.Net.LiveSession.Instance;
        FieldData fd = null;
        try { fd = FieldData.FindByXBlock(assets.Packs, xblock); }
        catch (Exception e) { GD.PushWarning("minimap field data: " + e.Message); }
        // UIMinimapDialog::OnLoadComplete (uiminimapentity.cpp:1107-1110): FUN_1418fd2f0() closes the minimap in a home field (mapType 3), where UIHomeInfoDialog owns the top-right slot.
        bool inHome = fd?.MapType == 3 || (fd == null && live?.FieldId is int fid && HomeOptionHost.FieldIsHome(assets.Packs, fid));
        if (inHome) return;
        MinimapInfo info = null;
        try { info = MinimapInfo.Parse(Ms2.Formats.World.MapXBlock.Load(assets.Packs, xblock)); }
        catch (Exception e) { GD.PushWarning("minimap: " + e.Message); }
        var model = NewModel(hudModel);       // BuildNpcRewardPreview's boss tooltip reads the local player
        model.Field.Name = MapName();
        model.Field.HouseName = Ms2.Ui.AddressTable.FieldHouseName(live?.CubeMap, ApartmentTexts);
        bool pingAllowed = fd?.MinimapPing ?? false, invisible = fd?.MinimapInvisible ?? false;
        model.Field.MapLevel = fd?.MapLevel;
        if (fd != null) model.Field.MapId = fd.Id;
        // PC::GetMastery(1): the own user block's mastery list, index 1 = fishing (live: the session's, which OnMastery keeps
        // current; offline the fixture's). The player is the HUD's, so the fishing book and the world map read the same value.
        if ((live?.Me.User ?? data.Player).Mastery is { Length: > 1 } mastery) model.Player.FishingMastery = (uint)mastery[1];
        model.Field.Channel = LiveChannel() is int and > 0 and var chNow ? chNow : (int)data.Player.Channel;
        var chRows = LiveChannels();
        var chList = new int[chRows.Length];
        for (int i = 0; i < chList.Length; i++) chList[i] = chRows[i].Id;
        model.Field.Channels = chList.Length > 0 ? chList : new[] { model.Field.Channel };
        long selfId = live?.CharacterId ?? 0;
        var c = minimapSide = new Ms2.Ui.Hud.MinimapController
        {
            ImageName = info?.ImageEntry,
            MinimapInvisible = invisible,
            InHomeField = false,
            Viewport = info,
            CharacterId = selfId,
            Gms2 = LobbyFeatures.RegionOf(assets.Packs) == 2,
            QuestDisplay = static () => GameOptions.Etc,
            // FUN_141028be0(id, picture, 1): the downloaded picture, else (none, or not downloaded yet) the default image
            PlayerImage = Ms2Godot.Net.ProfileImageService.Images.Path(selfId, live?.Me?.User?.Picture ?? "", true),
            LocalPlayer = LocalMinimapPlayer,
            ChangeChannel = ChangeChannel,
            ChannelLoad = LiveChannelLoad,
            ChannelListOpened = () => Ms2Godot.Net.LiveSession.Instance?.RequestChannelLoad(),
            ChannelGroupName = menuGroup,
            PingAllowed = pingAllowed,
            Send = live != null ? live.SendMinimapPing : null,
            CharacterName = MinimapPingName,
            Relation = MinimapRelation,
            OtherPlayerVisibility = MinimapOtherPlayerVisibility,
            SystemSound = key => FieldAudio.Instance?.PlayUi(key),
            HomePosition = MinimapHomePosition,
            FieldId = fc.FieldId,
            Buddies = CommunityBook(),
            OwnHomeMapId = () => Ms2Godot.Net.LiveSession.Instance?.Home is { HasNoHome: false, Info: { } hi } ? hi.Field20 : null,
            HousePosition = MinimapHousePosition,
            BuddyHomeAddress = b => Ms2Godot.Net.LiveSession.Instance is { } bl
                ? AddressTable.FormatChecked(bl.UgcMaps(), id => hudModel.Tables.MapName(id), b.HomeMapId, b.HomePlot, b.HomeName,
                    b.HomeApartment, ApartmentTexts) : b.HomeName,
            MapNameOf = id => hudModel.Tables.MapName(id) ?? "",
            HomeAddress = () => Ms2Godot.Net.LiveSession.Instance is { } hl
                ? AddressTable.HomeAddress(hl.Home, hl.UgcMaps(), id => hudModel.Tables.MapName(id), ApartmentTexts) : "",
            RememberState = Settings.RememberUtilityPanels,
            TabToggleMode = Settings.MinimapTabToggle,
            WheelZoom = Settings.MinimapWheelZoom,
            PlayerLevel = () => PlayerLevel,    // the taxi mark's level re-check (FUN_141a3a200)
            TaxiCallBestDriverLevel = Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("TaxiCallBestDriverLevel", 25),
        };
        Settings.MinimapOptionsChanged -= ApplyMinimapOptions;
        Settings.MinimapOptionsChanged += ApplyMinimapOptions;
        MovieLayerHost.Layers.Changed -= OnMinimapLayerChanged;
        MovieLayerHost.Layers.Changed += OnMinimapLayerChanged;
        Ms2.Ui.FieldMoveCover.Raised -= OnFieldMoveCoverRaised;
        Ms2.Ui.FieldMoveCover.Raised += OnFieldMoveCoverRaised;
        WireMinimapDungeons(c);
        WireMinimapPins(c, model.Field.MapId);
        c.DepthLayerSwapped += MinimapDepthLayer;
        c.WorldMap += ToggleWorldMap;       // OnWorldMap (uiminimapentity.cpp:1253): ToggleDialog(0x4e42)
        c.MorePlayers += ToggleCommunityFromMinimap;    // OnMorePlayers (uiminimapentity.cpp:1256-1263): SetTab(0) if closed, ToggleDialog(0x4e4d)
        c.PopupMenu += (x, y, charId) => EnsurePopupMenu().OpenForFieldPlayerById(x, y, charId, hudModel.Player);   // OnPopupMenu (:1282-1292)
        c.ReportVisible = live != null && Ms2.Ui.Hud.MinimapController.IsPlotReportable(live.CubeMap?.Owner ?? 0, live.OwnAccountId); // BuildUIData (uiminimapentity.cpp:3467-3470)
        c.Report = ReportCurrentPlotOwner;              // OnReport (:1301-1302, uicommon.cpp:310-328)
        try { MinimapMarks(fc, c); }
        catch (Exception e) { GD.PushWarning("minimap marks: " + e.Message); }
        try { MinimapNpcs(fc, c, model); }
        catch (Exception e) { GD.PushWarning("minimap npcs: " + e.Message); }
        // the pcs already shown get their proxies with the rest (BuildEntities); later ones come through vfunc_3 / vfunc_4
        if (live != null) foreach (var pc in live.ShownPcs) c.AddOtherPlayer(MinimapPc(pc));
        else if (minimapPcsFixture) MinimapPcsFixture(c);
        minimapModel = model;
        minimap = NewMinimap();
        minimapSlot.AddChild(minimap);
        EventFieldMinimapLoaded();          // uiminimapentity.cpp:1119-1124: LayoutAndClear on 0x4f00, 0x4f01, 0x4f5e
    }

    /// <summary>MyPC::GetHomePosition for the minimap's own home mark: the own plot's sale post on the loaded field (none offline).</summary>
    Vec3? MinimapHomePosition() =>
        Ms2Godot.Net.LiveSession.Instance is { } live && GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents { Map: { } map }
            ? Ms2.Ui.Hud.MinimapController.HomePositionOf(live.Home, live.FieldId, map.Entities) : null;

    /// <summary>CubeMapInformationService::TryGetHouseMarkPosition for a plot of the field the player is on.</summary>
    Vec3? MinimapHousePosition(int plot) =>
        GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents { Map: { } map }
            ? Ms2.Ui.Hud.MinimapController.SalePostPosition(plot, map.Entities) : null;

    Action unwatchMinimapPing;

    /// <summary>OnMinimapPing (scenestategame.cpp:6806-6815): FindMinimapDialog, then AddPing with the packet's uid, type and position.</summary>
    void WatchMinimapPings()
    {
        unwatchMinimapPing?.Invoke();
        if (Net.LiveSession.Instance is not { } live) return;
        Action<Ms2.Net.Packets.MinimapPingMessage> on = m =>
            minimapSide?.AddPing(m.Uid, m.Type, new Vec3(m.Position.X, m.Position.Y, m.Position.Z));
        live.MinimapPinged += on;
        unwatchMinimapPing = () => live.MinimapPinged -= on;
        unwatchMinimapPcs?.Invoke();
        Action<Net.RemoteLayer.ShownPc> shown = pc => minimapSide?.AddOtherPlayer(MinimapPc(pc));
        Action<int> left = id => minimapSide?.RemoveOtherPlayer(id);
        live.FieldPcShown += shown;
        live.FieldPcLeft += left;
        unwatchMinimapPcs = () => { live.FieldPcShown -= shown; live.FieldPcLeft -= left; };
        WatchMinimapNpcs();
    }

    Action unwatchMinimapPcs;
    bool minimapPcsFixture;             // --minimap-pcs-fixture: offline pcs around the own one, one per tier

    /// <summary>The offline shot's pcs: one per UpdateOtherPlayer tier (and a dead one) a few metres around the own pc.</summary>
    void MinimapPcsFixture(MinimapController c)
    {
        var tiers = new[] { MinimapController.PlayerRelation.Normal, MinimapController.PlayerRelation.PartyChief, MinimapController.PlayerRelation.Party,
            MinimapController.PlayerRelation.Guild, MinimapController.PlayerRelation.Buddy, MinimapController.PlayerRelation.Normal };
        c.Relation = (id, _) => tiers[(int)(id - 900) % tiers.Length];
        for (int i = 0; i < tiers.Length; i++)
        {
            double a = i * Math.PI * 2 / tiers.Length;
            float dx = (float)(Math.Cos(a) * 900), dy = (float)(Math.Sin(a) * 900);
            bool dead = i == tiers.Length - 1;
            c.AddOtherPlayer(new MinimapController.OtherPlayer
            {
                ObjectId = 900 + i, CharacterId = 900 + i, Name = "pc" + i, Image = Net.ProfileImageService.Images.Path(900 + i, "", true),
                Position = () => { var p = LocalMinimapPlayer().Item1; return new Vec3(p.X + dx, p.Y + dy, p.Z); },
                Dead = () => dead,
            });
        }
    }

    /// <summary>UIMinimapDialog::AddProxy's view of another pc: BuildPlayerData's picture (FUN_141028be0(id, portrait, 1)),
    /// name and today memo, its position and its dead flag.</summary>
    static MinimapController.OtherPlayer MinimapPc(Net.RemoteLayer.ShownPc pc)
    {
        var at = pc.Position;
        return new MinimapController.OtherPlayer
        {
            ObjectId = pc.ObjectId, CharacterId = pc.CharacterId, Name = pc.Name, TodayMemo = pc.Motto,
            Image = Net.ProfileImageService.Images.Path(pc.CharacterId, pc.Picture, true),
            Position = () => { var v = at(); return new Vec3(v.X, v.Y, v.Z); },
            Dead = pc.Dead,
        };
    }

    /// <summary>
    /// UpdateOtherPlayer's tests (uiminimapentity.cpp:3207-3223): CPartyManager::FindMemberByCharId (the leader is the chief),
    /// CGuildManager::FindMemberByName, CBuddyManager::FUN_140ae4d70. Loops, not the books' LINQ finds: the minimap asks
    /// each refresh round. Null with no own pc (GetLocalPlayer()==0, :3199; SelfObjectId is -1 before the own FieldAddUser,
    /// after a field change and after quit): the proxy keeps its state.
    /// </summary>
    static MinimapController.PlayerRelation? MinimapRelation(long characterId, string name)
    {
        if (Net.LiveSession.Instance is not { } live || live.SelfObjectId < 0) return null;
        if (live.Party.Find(characterId) != null)
            return live.Party.LeaderId == characterId ? MinimapController.PlayerRelation.PartyChief : MinimapController.PlayerRelation.Party;
        if (live.Guilds.Info?.Members is { } members)
            for (int i = 0; i < members.Count; i++)
                if (string.Equals(members[i].Name, name, StringComparison.OrdinalIgnoreCase)) return MinimapController.PlayerRelation.Guild;
        return live.Buddies.IsFriend(characterId) ? MinimapController.PlayerRelation.Buddy : MinimapController.PlayerRelation.Normal;
    }

    /// <summary>UIMinimapDialog::RefreshOtherPlayer's PK, PvP, Hide &amp; Seek, and StateObserver (0x3f) visibility rules (uiminimapentity.cpp:3127-3184).</summary>
    MinimapController.OtherPlayerVisibilityResult MinimapOtherPlayerVisibility(long characterId, int objectId)
    {
        var live = Net.LiveSession.Instance;
        bool hasLocal = live != null && live.SelfObjectId >= 0;
        int pkMode = slotField?.PkMode ?? 0;
        bool isParty = hasLocal && live.Party.PartyId != 0 && live.Party.Find(characterId) != null;
        var ownPvp = hasLocal ? live.OwnPvp : default;
        int hsTeam = hasLocal ? (live.OwnHideAndSeek?.Team ?? 0) : 0;
        var (found, stateId, otherPvp, buffHidden, dead) = live != null ? live.MinimapPcInfo(objectId) : default;
        int survival = hasLocal ? live.GlobalSurvivalKind : 0;
        int rank = 0;
        bool hasRank = false;
        if (hasLocal && found && (ownPvp.IsMode2 || ownPvp.IsOnePunchMode))
        {
            rank = live.PvpRanking.RankOf(characterId);
            if (rank > 0) hasRank = live.PvpRanking.At(rank)?.HasRank == true;
        }
        return MinimapController.EvaluateOtherPlayerVisibility(
            hasLocal, pkMode, isParty, ownPvp, hsTeam, found, stateId, otherPvp, buffHidden, rank, hasRank,
            survival, survival != 0 && live.SurvivalScan, dead);
    }

    /// <summary>
    /// GetCharacterName @0x141a45d50 (uiminimapentity.cpp:2620): the field pc's name by character id, else "" (the
    /// controller then asks its pc proxies, :2625-2629).
    /// </summary>
    static string MinimapPingName(long characterId)
    {
        if (Net.LiveSession.Instance is not { } live) return "";
        foreach (var u in live.FieldUsers())
            if (u.CharacterId == characterId) return u.Name ?? "";
        return "";
    }

    /// <summary>
    /// The field's places for BuildEntities: the portals (UpdatePortal / SetFromPortal, with their guide arrows), BuildTaxi
    /// (the first MS2TaxiStation world object) and BuildMapObjects (MS2Minimap); the npcs and named objects are the
    /// controller's own (<see cref="MinimapNpcs"/>). The icons and layers are
    /// <see cref="MinimapIcons"/>'s ports of UIMinimapEntity's.
    /// </summary>
    void MinimapMarks(World.FieldContents fc, Ms2.Ui.Hud.MinimapController c)
    {
        var marks = c.Marks;
        // the field meta table the quest table already read (QuestTable.Load), not a second parse of fieldmetadata.xml
        // (none without the table: no portal npcs and no taxi, the other marks still placed)
        var meta = FieldMeta.EntryOf(assets.Packs) != null ? QuestMapGraph.SharedMeta(assets.Packs) : null;
        if (meta != null)
        {
            c.NpcFieldOpen = NpcFieldOpen;
            c.NpcWindowStamp = () => meta.NpcWindowStamp(NpcWindowTime, Ms2.Net.MsTime.CalcZoneOffset);
        }
        var icons = minimapIcons = new MinimapIcons(assets.Packs, World.FieldContents.Npcs(assets.Packs), new GameStrings(assets.Packs, assets.Language),
            meta?.FieldNpcs ?? new Dictionary<int, List<int>>(), meta == null ? Array.Empty<int>() : meta.TaxiStations.Keys, meta == null ? null : meta.ConnectedFields, meta?.TimedNpcFields, (n, f) => c.NpcFieldOpen(n, f));
        icons.DungeonRooms = () => hudModel?.Tables.DungeonRooms;
        c.Icons = icons;
        // every portal of the field gets its proxy, a hidden one too: RefreshPortal shows it when FUN_14169d1d0 (the minimap
        // flag and IsShown) turns true. Live, the portals are the server's (WorldService's proxies: one per registered portal,
        // RegisterPortal's AddProxyObject): an xblock portal the server never lists has no proxy and no mark, a spawned one
        // has its mark, and the later registers and removes add and remove marks. Offline the xblock's portals stand in.
        unwatchMinimapPortals?.Invoke();
        unwatchMinimapPortals = null;
        minimapXblockPortals = fc.Portals.All.Select(p => p.Id).ToArray();      // perf-ok: once per field load, read only by the scripted minimap check
        if (Ms2Godot.Net.LiveSession.Instance is { } live)
        {
            if (live.Portals is { } lps && lps.FieldId == fc.FieldId) unwatchMinimapPortals = c.WatchPortals(lps, icons, fc.FieldId);
        }
        else
            foreach (var p in fc.Portals.All)
            {
                int field = fc.FieldId, target = p.TargetField, type = (int)p.Entity.Number("PortalType"), id = p.Id;
                bool own = p.Visible && p.Entity.Bool("MinimapIconVisible", true);
                var e = icons.Portal(field, target, type, own, true, c.HomeIconFor(target), p.Visible, portalId: id);
                if (e == null) continue;
                var at = p.Position;
                marks.Add(new()
                {
                    Entity = e, Position = () => at, ShowGuide = true, HasPortal = true, PortalType = type, PortalId = id,
                    PortalVisible = () => own,
                    FromPortal = () => icons.Portal(field, target, type, own, true, c.HomeIconFor(target), p.Visible, portalId: id),
                    PortalDest = () => target > 0 && icons.IsIndoor(target) ? target : 0,
                    PortalTarget = () => target,
                });
            }
        static bool IsModel(FieldEntity e, string model) =>
            string.Equals(e.ModelName, model, StringComparison.OrdinalIgnoreCase) || e.HasMixin(model);
        void Place(MinimapIcons.Entity e, Vec3 at, bool taxi = false, bool bestTaxi = false, string tooltip = null, int groupType = 1)
        {
            if (e != null) marks.Add(new() { Entity = e, Position = () => at, IsTaxi = taxi, IsBestTaxi = bestTaxi, TooltipText = tooltip, GroupType = groupType });
        }
        if (icons.HasTaxi(fc.FieldId) && fc.Map?.Entities.FirstOrDefault(e => IsModel(e, "MS2TaxiStation")) is { } taxi)
        {
            int bestLevel = Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("TaxiCallBestDriverLevel", 25);
            bool best = PlayerLevel >= bestLevel;
            Place(MinimapIcons.Taxi(data.FoundTaxis.Contains(fc.FieldId), best, World.TaxiStations.HomeTaxiField(assets.Packs, fc.FieldId) == true,
                                    Net.LiveSession.Instance?.HasHomeTaxiPrivilege() == true), taxi.Position, taxi: true, bestTaxi: best, groupType: 2);
        }
        MinimapTelescopes(fc, marks);
        if (c.Gms2 && Net.LiveSession.Instance?.UgcMaps() is { } ugcMaps)
            marks.AddRange(Ms2.Ui.Hud.MinimapController.ApartmentMarks(fc.Map?.Entities ?? Enumerable.Empty<FieldEntity>(),
                g => ugcMaps.GroupOf(fc.FieldId, g), hudModel.Tables.MapName(fc.FieldId)));
        // BuildTriggers (before BuildMapObjects): the trigger meshes and actors with an icon, shown and hidden by their events
        // (an actor's IsVisible as its events left it, read at the build)
        var fieldTriggers = FindField(this)?.Triggers;
        foreach (var t in MinimapIcons.TriggerMarks(fc.Map?.Entities ?? Enumerable.Empty<FieldEntity>()))
        {
            var at = t.Position;
            var entity = fieldTriggers?.ActorShown(t.Id) is bool shown ? t.Entity with { Visible = shown } : t.Entity;
            marks.Add(new() { Entity = entity, Position = () => at, IsTrigger = true, TriggerId = t.Id, GroupType = 7 });
        }
        WatchMinimapTriggers(c);
        foreach (var e in fc.Map?.Entities.Where(e => IsModel(e, "MS2Minimap")) ?? Enumerable.Empty<FieldEntity>())
        {
            // UIMinimapEntityMapObject::GetText (@0x141a34700, uiminimapentity.cpp:943-951): property 0x794e257e (MinimapIconToolTip) via GetStringByKey
            string key = e.Get("MinimapIconToolTip");
            string tip = !string.IsNullOrEmpty(key) ? hudModel.Tables.Common(key) ?? "" : null;
            Place(MinimapIcons.MapObject(e.Get("MinimapIconFrame")), e.Position, tooltip: tip, groupType: 8);
        }
    }

    Action unwatchMinimapTriggers;

    /// <summary>
    /// The trigger events' SetTriggerVisible (triggeractioncli.cpp:702-704, :724-726): each actor event and each mesh event whose
    /// fade started shows or hides the mark of that trigger object (a house field has no such marks, FUN_1418fd2f0).
    /// </summary>
    void WatchMinimapTriggers(Ms2.Ui.Hud.MinimapController c)
    {
        unwatchMinimapTriggers?.Invoke();
        unwatchMinimapTriggers = null;
        if (FindField(this)?.Triggers is not { } triggers) return;
        Action<int, bool, bool> on = (id, visible, entityFollows) => c.SetTriggerVisible(id, visible, CurrentFieldMapType() == 3, entityFollows);
        triggers.MinimapVisible += on;
        unwatchMinimapTriggers = () => triggers.MinimapVisible -= on;
    }

    Action unwatchMinimapPortals;
    /// <summary>The field's xblock portal ids at the minimap's build (a scripted run compares them with the marks).</summary>
    int[] minimapXblockPortals = Array.Empty<int>();

    /// <summary>
    /// BuildTelescope (@0x141a3df40, uiminimapentity.cpp:2791), after BuildTaxi: a mark for each MS2Telescope of the field whose interact row
    /// rewards a telescope's first use (<see cref="MinimapIcons.TelescopeMarked"/>), enabled once this character used it.
    /// </summary>
    void MinimapTelescopes(World.FieldContents fc, List<Ms2.Ui.Hud.MinimapController.Mark> marks)
    {
        // perf-ok: once per field load
        foreach (var t in MinimapIcons.TelescopeMarks(fc.Map?.Entities ?? Enumerable.Empty<FieldEntity>(), () => InteractObjectTable.Shared(assets.Packs)))
        {
            var (id, at) = t;
            MinimapIcons.Entity Now() => MinimapIcons.Telescope(Net.LiveSession.Instance?.Me.UsedInteractIds.Contains(id) == true);
            marks.Add(new()
            {
                Entity = Now(), Remade = Now, Position = () => at, GroupType = 3, TelescopeId = id,
                TooltipText = hudModel.Tables.Common("s_word_telescope"),
            });
        }
    }

    /// <summary>The local player for RefreshLocalPlayer: its position, GetPlayerHeading and dead state (none offline).</summary>
    (Vec3, float, bool) LocalMinimapPlayer()
    {
        if (player == null) player = FindPlayer(this);
        if (player == null || !player.IsInsideTree()) return (default, 0, false);      // the HUD may go with its field
        float heading = 0;
        field ??= player.GetParent() as Field ?? FindField(this);
        // UIMinimapDialog::GetPlayerHeading (@0x141a45920, uiminimapentity.cpp:2675-2693) uses PCBase::vfunc_67 (active camera
        // yaw, not follow m_68): follow ms2yaw = 180 - godotMoveYaw; zero flat dir (straight-down) gives atan2(0,0)=0 -> 270 - rotZ.
        if (field != null && player.Visual != null)
            heading = PlayerHeading(player.CameraYawValid ? 180f - Mathf.RadToDeg(player.CameraYaw) : 0f, player.FacingRotZ);
        return (ToMs2(player.GlobalPosition), heading, Net.LiveSession.Instance?.Me.Dead == true);
    }

    /// <summary>
    /// UINoticeDialog (0x4ee9), run from its movie with <see cref="NoticeDialogController"/>: the field's HUD opens it when
    /// the NoticeDialogUrl constant is set (CUIService, uiservice.cpp:742; Define default "", unit_1402ab440_constantsblocks
    /// :1510). Loaded once and kept across relayouts.
    /// </summary>
    void NoticeTab(Control ui, ClientConstants constants)
    {
        if (string.IsNullOrEmpty(constants.String("NoticeDialogUrl", ""))) return;
        noticeOpenTicks = (uint)constants.Int("NoticeDialogOpenSeconds", 0);     // added raw to the tick (SetHideAt @0x141009950)
        if (notice == null)
        {
            var nc = new NoticeDialogController { NoticeUrl = constants.String("NoticeDialogUrl", ""), ExpandUrlPrefix = WebBrowser.Service.ExpandUrlPrefix, Service = WebBrowser.Service };
            nc.ToggleWebBrowser += ToggleWebBrowser;     // OnMaviewButtonClick (uinoticedialog.cpp:260)
            nc.NewsRequested += (flag, id) => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.NewsNotificationRequest(flag, id));
            notice = new MovieDialog(assets, nc, hudModel, ScreenMode.PixelSize(GetWindow()));
            if (WebHost.Pages != null) WebHostNode.Attach(notice, NoticeDialogController.BrowserId);
        }
        ui.AddChild(notice);
    }

    MovieDialog smartPushMovie;         // uismartpush (UISmartPush, 0x4ef7)
    SmartPushManager smartPushManager;

    /// <summary>
    /// UISmartPush (0x4ef7), the strip of smart push buttons, and the CSmartPushManager that adds and removes them
    /// (uismartpush.cpp, smartpushmanager.cpp). Loaded once and kept across relayouts.
    /// </summary>
    /// <summary>CGameRule GetAutoFishingSale (FUN_140479900) / GetAutoPlayInstrumentSale for the push of that content; 0 without a session.</summary>
    static uint AutoActionSale(string content) => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales is { } s
        ? content == "AutoFishing" ? s.AutoFishingSale : s.AutoPlayInstrumentSale
        : 0;

    void SmartPushStrip(Control ui)
    {
        if (smartPushMovie == null)
        {
            var strip = new SmartPushStripController();
            smartPushManager = new SmartPushManager(hudModel.Tables.SmartPush, SmartPushNotices, key => hudModel.Tables.Common(key) ?? "", new SmartPushField
            {
                HasPlayer = () => true,
                IsRiding = () => player?.Mount != null,                                  // MyPC::IsRiding
                RideeType = () => player?.Mount?.Data.Type ?? 0,
                SurvivalField = () => (Ms2Godot.Net.LiveSession.Instance?.GlobalSurvivalKind ?? 0) != 0,
                EventBuff = t => ownBuffs?.HasEnabledWithEventBuffType(t) == true,       // additionalcli_2.cpp:407
                AdventureReached = () => AdventureLevelTable().IsReached((uint)hudModel.Player.AdventureLevel),   // vfunc_141 = m_n1208, the prestige level
                FishingAllowed = () => Ms2Godot.Net.LiveSession.Instance?.Fishing.Fishing == true,                // CFishingManager::FUN_140954150
                FishingBiteNone = () => Ms2Godot.Net.LiveSession.Instance?.Fishing.BiteEnd == 0,                  // CFishingManager::FUN_140cdbb90
                SendFishingMode9 = () => Ms2Godot.Net.LiveSession.Instance?.SendFishingMode9(),                   // CFishingManager::SendFishingMode9
                SaveAutoFishingMoneyType = kind => { GameOptions.Etc.AutoFishingLastExtendMoneyType = kind; GameOptions.SaveCharacterSettings(); },   // smartpush.cpp:497-498
                SaveAutoFishingPackage = i => { GameOptions.Etc.AutoFishingLastPackageIndex = i; GameOptions.SaveCharacterSettings(); },   // smartpush.cpp:595-596
                SaveAutoInstrumentPackage = i => { GameOptions.Etc.AutoPlayInstrumentLastPackageIndex = i; GameOptions.SaveCharacterSettings(); },   // :848-849
                PlayInstrumentAutoPlay = () => instrumentDialog?.AutoPlay == true,       // UIPlayInstrumentDialog::GetAutoPlay (:698)
                Instrument = () => instrumentManager is { Performing: true, Remote: false } ? (instrumentManager.Ensemble ? 2 : 1) : 0,
                FindNearbyGatheringRecipe = kind => Ms2Godot.Net.LiveSession.Instance?.FindNearbyGatheringRecipeForSmartPush(kind) ?? 0,
                FindNearbyFunctionCubeRecipe = kind => Ms2Godot.Net.LiveSession.Instance?.FindNearbyFunctionCubeRecipeForSmartPush(kind) ?? 0,
                RecipeName = id => hudModel.Tables.MasteryRecipeName(id),
                RecipeMaxGatherCount = id => hudModel.Tables.MasteryRecipes.MaxGatherCount(id),
                CountInventoryItem = (id, tag) => Ms2Godot.Net.LiveSession.Instance?.CountInventoryItemForSmartPush(hudModel.Tables.Items, id, tag) ?? 0,
                ItemName = id => hudModel.Tables.ItemName((int)id),
                StartAutoInteraction = (id, count, recipe) => Ms2Godot.Net.LiveSession.Instance?.StartAutoInteraction(id, count, recipe),
                FindBestBuffItemId = ability => SmartPushManager.BestBuffItemId(BagCategory(SmartPushManager.BuffItemCategory),
                    hudModel.Tables.Skills.Skills, hudModel.Tables.Additional, ability),
                UseBuffItem = id => CastItemSkill(BagFirstById(id)),                      // FUN_140a5e2e0 then FUN_140a635f0
                FirstUseRedMerat = id => SmartPushTable.IsFirstUseRedMerat(id, hudModel.IsFeatureEnabled(0x10c)),
                Sale = AutoActionSale,                                                    // GetAutoFishingSale / GetAutoPlayInstrumentSale
                AutoFishingPackageName = () => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.AutoFishingName ?? "AutoFishing",
                AutoInstrumentPackageName = () => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.AutoPlayInstrumentName ?? "AutoPlayInstrument",
                GetAutoFishingCount = GetFishingAutoCount,                                // the one count SystemShop mode 4 shows
                SetAutoFishingCount = SetFishingAutoCount,
                ExtendAutoFishMaxCount = () => hudModel.Tables.ExtendAutoFishMaxCount,
                GetAutoInstrumentCount = () => instrumentAutoCount,
                SetAutoInstrumentCount = n => { instrumentAutoCount = n; if (SystemShopDialogOpen) systemShop.RefreshInstrument(); },
                ExtendAutoInstrumentMaxCount = () => hudModel.Tables.ExtendAutoPlayInstrumentMaxCount,
                IsSystemShopOpen = () => SystemShopDialogOpen,
                OpenSystemShopMode5 = () => OpenSystemShopDialog(5),
                CloseSystemShop = CloseSystemShopDialog,
                CanPayMerat = (price, firstUseRed) => SmartPushManager.CanPayMeratBalance(
                    hudModel.Player, hudModel.HasLocalPlayer, hudModel.IsFeatureEnabled(Ms2.Ui.Feature.RedMerat), price, firstUseRed),
                CanPayMeso = price => SmartPushManager.CanPayMesoBalance(hudModel.Player, hudModel.HasLocalPlayer, price),
                ShowLackMerat = () => SmartPushNotices.ShowLackMeratAsk(),
                ShowLackMeso = () => SystemNoticeText(hudModel.Tables.Common(0x34)),
                ShowSystemNotice = SystemNoticeText,
                ShowSimpleBox = msg => MessageBoxQueue.ShowMessageBox(msg, 0, null, ""),
                ReplaceObjectAndValueWords = ReplaceWords,
                FormatCommon = (id, args) => Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(id), args),
                BuffTooltipDesc = (id, lv) => hudModel.Tables.AdditionalDescription((uint)id, (ushort)lv, "tooltipDescription"),
                CreateRequireItem = (itemId, count) =>
                {
                    if (hudModel.Tables.Items.Get((int)itemId) is not { } d || Ms2.Ui.Items.Item.Create(d, d.Rank) is not { } item) return null;
                    item.SetCountClamped(count);
                    return (item, new Ms2.Ui.Items.ItemTooltip(hudModel, 0).Name(item), hudModel.Tables.Items.TextColor);
                },
            })
            {
                Strip = strip,
                Suppressed = () => GameOptions.Current.StatusOption.DisplayHideSmartPush,
            };
            strip.PushClicked += smartPushManager.OnPushClicked;
            strip.Hidden += smartPushManager.ResetPushStates;
            if (Ms2Godot.Net.LiveSession.Instance?.GameRuleSales is { } sales)
            {
                // GameEventSaleAutoFishingCli / GameEventSaleAutoPlayInstrumentCli: a start or stop refreshes the strip (gameeventcli.cpp:361-392)
                var manager = smartPushManager;
                Action refresh = manager.RefreshStrip;
                sales.AutoActionChanged += refresh;
                unwatchAutoActionSale = () => sales.AutoActionChanged -= refresh;
            }
            smartPushMovie = new MovieDialog(assets, strip, hudModel, ScreenMode.PixelSize(GetWindow()));
        }
        ui.AddChild(smartPushMovie);
    }

    bool fieldSwapQueued;
    /// <summary><see cref="SwapField"/> at the end of this frame, once however many moves ask for it: a second swap would take the field the
    /// first one just made out again, and with it the move it was made for.</summary>
    internal void QueueFieldSwap()
    {
        if (fieldSwapQueued) return;
        fieldSwapQueued = true;
        CallDeferred(MethodName.SwapField);
    }

    /// <summary>The xblock of the field this scene runs: the first field's, then each move's target (<see cref="SwapField"/>), else --field.</summary>
    string xblock;
    /// <summary>That field's id (0 when the xblock has no field row): the offline field id of the quest and map windows.</summary>
    int xblockFieldId;
    int XblockFieldId()
    {
        try { return FieldData.FindByXBlock(assets.Packs, xblock)?.Id ?? 0; }
        catch (Exception e) { GD.PushWarning("field id: " + e.Message); return 0; }
    }
    Node fieldScene;                        // field.tscn's instance, this scene's child
    bool worldLoadPending;                  // a move's field is loading: WorldLoadComplete runs at its load complete
    bool fieldNamePending = true;           // the first field, then each move's (SwapField): CUIService::FUN_141adba40 field-name banner
    QuestButtonInputs questGuideInputs;

    /// <summary>The number of field moves this scene has run, for checks.</summary>
    public int FieldMoves { get; private set; }

    /// <summary>
    /// A field move under this HUD (FieldContents, where the client's LoadMap runs WorldService FUN_141bbc580,
    /// worldservice_1.cpp:9962). The client keeps CUIService and the scene for the process; the old world's unload closes the
    /// dialogs (<see cref="CloseClosableDialogs"/>) and the next entry opens the base ones again. So the HUD stays, the field scene is freed and a new one is made at the same place, and the
    /// per-field parts are reset in the client's order:
    /// <list type="number">
    /// <item>FUN_141bbc580 :9973 CUIService FUN_141adc3d0 = CloseDialog(eUI_4f38) (uiservice.cpp:1567), the pet system
    /// dialog: not ported here, nothing to close.</item>
    /// <item>:10019 FUN_141adb900 (uiservice.cpp:1316): UIUpperHpBar FUN_141b4d0a0 (uiupperhpbar.cpp:367) removes the buff
    /// displays of its entities (<see cref="Ms2.Ui.Hud.UpperHpBarController.RemoveAllBuffDisplays"/>; the entities, their
    /// strips and the shown state stay, as in the client); the loading screen's StartProgress (the move's cover); UnloadBackgroundMovie (the
    /// background movie is the login's here, none in a field); FUN_141ad9dc0 (uiservice.cpp:626) =
    /// GFxMovieDamage::UnloadExpiredFonts (@0x140b61ce0), whose UIDamageText::ClearAll is <see cref="DamageText.ClearAll"/>
    /// (its font expiry has no counterpart); the cutscene's ClearTalks (:1329,
    /// <see cref="Ms2.Ui.Hud.CutSceneCinematic.ClearTalks"/>: the queued lines, the shown one and its voice); FUN_141adbcd0(0) =
    /// UISwfEntityManager::SetEnabled(false) (uiswfentitymanager.cpp:794, m_0a, the hide-UI key's state:
    /// <see cref="MovieLayers.SetHudHidden"/>); m_b120 = 1 (a SetMode is deferred while it is set,
    /// uiservice.cpp:1375; no mode change is ported).</item>
    /// <item>UISceneGame::vfunc_56 (WorldUnLoadComplete, @0x141ac78f0, uiscenegame.cpp:300):
    /// <see cref="WorldUnLoadComplete"/>, with the play scene's part and the non-0x620001d sub-scene reset +
    /// UITalkManager::SendNpcTalkMode0 (:303-306, <see cref="MovieLayers.ResetToField"/>). STILL-OPEN: the AS scene's
    /// WorldUnLoadComplete in the UISceneEntity::vfunc_56 base call has no counterpart.</item>
    /// </list>
    /// Then the new field's load complete runs vfunc_55 (<see cref="WorldLoadComplete"/>). The HUD's own hold on the old
    /// field (the own PC's name tag, HP bar and damage numbers, the minimap, the field facts) is dropped and found again in
    /// the new field. STILL-OPEN: whether the client's minimap is rebuilt at a move or refreshed in place
    /// (UIMinimapDialog::OnLoadComplete -> BuildUIData / BuildField, uiminimapentity.cpp:1104) is not traced; it is opened
    /// again for the new field, as at field entry.
    /// </summary>
    public void SwapField()
    {
        fieldSwapQueued = false;
        ExitPhotoMode(PhotoModeExitReason.FieldChange);
        ExitStateObserverCleanly();                  // StateObserver::vfunc_5 on field unload
        RestoreHideAndSeekHud();                     // HideAndSeek mode 2/3 & hidden props cleanup on field leave
        RestorePlayArcadeHud();                      // PlayArcade mode 0 HUD hiding & mode 14 flag 0x200 cleanup on field leave
        ResetPvpObserverForFieldExit();              // UIPvPObserverDialog::vfunc_67: clear UIDamageText observer mode on field leave
        TargetBar?.RemoveAllBuffDisplays();          // FUN_141adb900 -> UIUpperHpBar FUN_141b4d0a0
        damageText?.ClearAll();                      // FUN_141ad9dc0 -> UIDamageText::ClearAll
        cinematicLive?.Cinematic?.ClearTalks();      // FUN_141adb900 (uiservice.cpp:1329): the old field's cutscene lines and their voice
        RoomTimerMapChange();
        MovieLayerHost.Layers.SetHudHidden(false);   // FUN_141adb900 (uiservice.cpp:1330): FUN_141adbcd0(0)
        int fieldAt = -1;
        if (fieldScene != null && IsInstanceValid(fieldScene))
        {
            fieldAt = fieldScene.GetIndex();
            RemoveChild(fieldScene);                 // fires TreeExiting -> UnloadFieldBuffs + guide?.StopAndUpdate() first (worldservice_1.cpp:10021-10111)
            fieldScene.QueueFree();
        }
        WorldUnLoadComplete();                       // UISceneGame::vfunc_56 -> FUN_141adad20 (worldservice_1.cpp:5763)
        if (fieldAt >= 0)
        {
            xblock = World.FieldContents.PendingXBlock ?? xblock;
            xblockFieldId = XblockFieldId();
            AddChild(fieldScene = GD.Load<PackedScene>("res://field.tscn").Instantiate());
            MoveChild(fieldScene, fieldAt);
        }
        // the PC is rebuilt in a fresh state at a field change (CStateManager), so no microgame state or banner carries over;
        // the state sync leaves the old PC's banner and rps/dance state while it is still the own PC
        microgame?.ToIdle();
        player = null; field = null;
        ownTagMagics.Clear();                        // their owner is gone (FindObjectById, magicdata.cpp:1399): no box of theirs in the new field
        playerNameTag?.FieldChanged();
        playerBar?.FieldChanged();
        epGauge?.FieldChanged();
        tombBar?.FieldChanged();
        playerInfo?.FieldEntered();
        ResetQuestNavigation();
        MinimapDepthLayer(minimap?.Host.Controller.LoadLayer ?? 0);   // a held large map is let go with its field
        if (minimap != null) { minimap.Host.Unload(); minimap.GetParent()?.RemoveChild(minimap); minimap.QueueFree(); }
        minimap = null; minimapSide = null;
        EndMinimapPins();
        minimapOpened = false;
        unwatchMinimapTriggers?.Invoke();           // the trigger marks go with the minimap
        unwatchMinimapTriggers = null;
        slotField = null; slotFieldId = null; slotRefreshWorld = null; slotRefreshStamp.Clear();       // the quick slots' field facts (FieldData of the field)
        communityFieldId = null;
        if (questGuideSide != null)
        {
            questGuideSide.FieldId = xblockFieldId;
            WaitQuestNavigation();
            // the client's tracker movie loads again in the new field, and OnLoadComplete (uiquesteventlistener.cpp:409)
            // runs BuildAll: the field mission panel, forceRegistGuide and the recommended quest's "Find <npc> ..." line
            // are read for the new field; the movie stays loaded here, so its bars go back to their loaded place and the
            // list is built again on the next frame
            questGuideSide.FieldEntered();
        }
        if (questGuideInputs != null) questGuideInputs.FieldId = xblockFieldId;
        if (questLogSide?.Detail != null) questLogSide.Detail.FieldId = xblockFieldId;
        StubHudData.Instance.LoadedFields.Add(xblockFieldId);      // FUN_141bd7bf0's candidates, tested when the tiles are read
        fieldEnterMoviePending = true;
        fieldNamePending = true;
        houseMarkEntry.FieldMoved();
        worldMapTrail.Entered(xblockFieldId, worldMapTable);
        if (worldMapSide != null) { worldMapSide.FieldId = xblockFieldId; worldMapSide.VisitedFields = VisitedFieldIds(); }
        SystemMenuFacts();
        FieldMoves++;
        worldLoadPending = true;
    }

    /// <summary>
    /// UISceneGame::vfunc_56 (WorldUnLoadComplete, @0x141ac78f0, uiscenegame.cpp:300), in its order: UISceneEntity::vfunc_56
    /// (uisceneentity.cpp:220) hands it to the play scene, UISceneGamePlay::vfunc_56 (@0x141aca500, uiscenegame.cpp:1150), which clears
    /// the massive event's stage, closes the closable dialogs (<see cref="CloseClosableDialogs"/>), and runs the play scene's
    /// FUN_141adad20(0x620001d) overlay unloads (uiservice.cpp:872-898, <see cref="FieldHudUnload.Unload"/>); then FUN_141add0b0
    /// runs vfunc_3 on the screen mask (0x4e55, FUN_1422dc080: its movie unloads) and on the system text (0x4e41, @0x141b15e80:
    /// its movie unloads and the parked line is forgotten). The shown lines go with the movie.
    /// </summary>
    /// <summary>
    /// CUIService::FUN_141adad20(0x620001d) (uiservice.cpp:860-898): tracks m_mapOpen2[0x620001d] so GameToGame's
    /// SceneChange.SceneLeft unloads old overlays before MigrateAsync connects, WorldUnLoadComplete skips a second
    /// pass (preserving new-server overlays opened during TakeEntry), and WorldLoadComplete re-arms it for the next warp.
    /// </summary>
    FieldHudUnload.Gate fieldHudUnloadGate;

    void UnloadFieldHudOverlays() => fieldHudUnloadGate.UnloadOnce(new FieldHudUnload.Overlays
    {
        KillCount = KillCount,
        GuideEvent = GuideEvent,
        ActionTooltip = ActionTooltip,
        GuildFlagTooltip = GuildFlagTooltip,
        PopupMenu = popupMenu,
        RewardNotify = rewardNotify,
        CastingBar = CastingBar,
        SidePopup = sidePopup,
        FameNotify = FameNotify,
        MicroRps = microRps,
        MicroDance = microDance,
        MicroDanceMessage = microDanceMessage,
        LapenshardBar = lapenshardBar,
        HouseMark = houseMark,
        StanceBar = StanceBar,
    });

    void WorldUnLoadComplete()
    {
        massiveEvent?.ClearStage();         // UISceneGamePlay::vfunc_56 (@0x141aca500): FindMassiveEvent(0x4e4c)->ClearStage
        gameMenu?.OnFieldUnloaded();        // UIGameMenuDialog::vfunc_67 (uigamemenudialog.cpp:831-832): clear m_order and m_enabled
        CloseClosableDialogs();
        LeaveCubeBeautyScene();             // UISceneGameBeautyShop::vfunc_56 -> vfunc_49 (uiscenegame.cpp:481-485): a cube's scene has no dialog to close it
        UnloadFieldHudOverlays();
        massiveEvent?.FieldReloaded();      // FUN_141adad20 / FUN_141ada6f0: the pane's unload and reload, its root shown again
        if (MovieLayerHost.Layers.ResetToField())
            Ms2Godot.Net.LiveSession.Instance?.EndTalkMode0();   // UISceneGame::vfunc_56 (@0x141ac78f0, uiscenegame.cpp:303-306)
        if (screenMask != null) { screenMask.Host.Unload(); screenMaskLayer.QueueFree(); }
        screenMask = null; screenMaskLayer = null;
        if (systemText != null) { systemText.Host.Unload(); systemText.GetParent()?.RemoveChild(systemText); systemText.QueueFree(); }
        systemText = null;
        SystemText?.ForgetParked();
    }

    /// <summary>
    /// CUIService::FUN_141ada610(0x620001d) (uiservice.cpp:1141) from the field unload (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150):
    /// once per entry into the play scene (m_mapOpen, set again by FUN_141ad9e50 when the next field's local player is made,
    /// worldservice_1.cpp:3140), CloseClosableDialogs (@0x141adc050, uiservice.cpp:1496): the message boxes dropped
    /// (<see cref="SceneChange.FieldUnloaded"/>), then every open dialog without flag 2 closed at once (vfunc_68), the timers, the
    /// revival, the shops and the ordinary windows alike, as at the scene leave (<see cref="OnSceneLeft"/>). The home menu is opened
    /// again in a home by <see cref="WorldLoadComplete"/>.
    /// </summary>
    void CloseClosableDialogs()
    {
        SceneChange.FieldUnloaded();
        CloseHomeMenuOnLeave();
        OnSceneLeft();
    }

    FieldEnterReopenContext CurrentFieldEnterReopenContext()
    {
        // Tab2 (PlotMode == 2) is intentionally false at field unload: FieldEntry.Enter() already called CubeMap.Reset()
        // before WorldUnLoadComplete(), and GameMenu / MainPlayerInfo / HighlightGameMenu are persistent HUD movies not
        // recreated by WorldLoadComplete(). ApplyTab2HudVisibility() enforces PlotMode == 2 on WorldLoadComplete and OnLoadUgcMap.
        return new FieldEnterReopenContext(
            Tab2: false,
            InParty: partyBook?.IsInParty == true,
            ShowFps: GameOptions.Current.GraphicOption.ShowFrameRate,
            IndividualDamageMeterOn: IndividualMeterOn(),
            ChaosDamageMeterOn: ChaosMeterOn(),
            HasNoticeDialogUrl: assets != null && !string.IsNullOrEmpty(FeatureElements.Constants(assets.Packs).String("NoticeDialogUrl", "")),
            HighlightGameMenuFeature: hudModel?.IsFeatureEnabled(HighlightGameMenuController.Feature) == true);
    }

    /// <summary>CUIService::FUN_141ad9e50 bTab2 (uiservice.cpp:728,737-740,778-779): hides GameMenu (0x4e28), MainPlayerInfo
    /// (0x4e5f), and HighlightGameMenu (0x4f75) when the new field is PlotMode == 2 and restores them otherwise.</summary>
    void ApplyTab2HudVisibility()
    {
        bool tab2 = Ms2Godot.Net.LiveSession.Instance?.CubeMap?.PlotMode == 2;
        DialogGates.ApplyTab2(tab2, gameMenu, playerInfo, highlightMenu);
    }

    /// <summary>CMeratMarketMan::CloseMarketAndClearAds (@0x140d5a290, meratmarketman.cpp:1615) for the live session.</summary>
    void CloseMarketAndClearAds()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        live.MeratHeld.CloseMarketAndClearAds();
        liveShop?.Purchases.MarketClosed();
    }

    /// <summary>
    /// UISceneGame::vfunc_55 (WorldLoadComplete, @0x141ac78a0): FUN_141add040 runs vfunc_2 on the screen mask (LoadSwf(10),
    /// uiscreenmask.cpp:47, with the new field's bgMask) and on the system text (its movie loads; a line parked during the
    /// load is shown).
    /// </summary>
    void WorldLoadComplete()
    {
        worldLoadPending = false;
        fieldHudUnloadGate.Rearm();         // CUIService::FUN_141ada6f0(0x620001d) (uiservice.cpp:793-800)
        ScreenMask();
        if (systemText == null && SystemText != null && systemTextSlot != null && IsInstanceValid(systemTextSlot)) LoadSystemText();
        gameMenu?.RefreshMenu();      // UIGameMenuDialog::OnLoadComplete (uigamemenudialog.cpp:855): rebuild entries, notify counts, up marks, home/quest/sky-fortress enable after field load
        ApplyTab2HudVisibility();     // CUIService::FUN_141ad9e50 bTab2 (uiservice.cpp:728,737-740,778-779): restore after leaving PlotMode == 2
        OpenGameMakerOnEntry();     // the Design Lab's console, our own feature (no retail caller)
        OpenHomeMenuOnEntry();
        OpenHomeInfoOnEntry();
        OpenHomeResizeOnEntry();
        PartyOnFieldEntry();        // the open list's 0x4e45 (uiservice.cpp:747): the kept party window refreshes and registers again
        OpenDtEventOnEntry();       // the open list's 0x4f01 at every field entry (uiservice.cpp:755)
        OpenSnowman();              // the open list's 0x4f5d while the event is held (uiservice.cpp:775)
        OpenEventWidgets();         // UIEventWidgetDialog::FUN_140c59350 at every field entry (uiservice.cpp:777)
        AdPushOnFieldEntry();       // UIAdPushDialog (0x4f34) opens and asks for the offers at every field entry (uiservice.cpp:776)
        IndividualDpsOnEntry();     // the open list's 0x4edf at every field entry (uiservice.cpp:749): a squad field closed the meter
        ChaosDpsOnEntry();          // the open list's 0x4f23 runs at every field entry (uiservice.cpp:751-754)
        PartyDpsOnEntry();          // opt-in remember utility panel state
        UpdateDiscordPresence();
    }

    Action unwatchDiscordField;
    /// <summary>Gives back the auto action sale change this scene hooked on the session's game rule (the session outlives the scene).</summary>
    Action unwatchAutoActionSale;

    /// <summary>Updates opt-in Discord Rich Presence on field entry, field swap, or dungeon party change (never per frame).</summary>
    void UpdateDiscordPresence()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        int mapId = live?.FieldId is int fid and not 0 ? fid : xblockFieldId;
        int dungeonRoomId = live?.DungeonRoomId ?? 0;
        var tables = hudModel?.Tables ?? (assets != null ? GameTables.Shared(assets.Packs, assets.Language) : null);
        string mapName = mapId != 0 && tables != null ? tables.MapName(mapId) ?? "" : MapName();
        string dungeonName = dungeonRoomId > 0 && tables != null ? tables.FieldEnteranceName(dungeonRoomId) ?? mapName : "";
        var user = live?.Me.User ?? Flow.Session.Chosen?.User;
        int level = user?.Level ?? (hudModel?.HasLocalPlayer == true ? hudModel.Player.Level : 0);
        int subJob = user != null ? (user.Job != 0 ? user.Job : user.JobCode * 10) : (hudModel?.HasLocalPlayer == true ? hudModel.Player.SubJob : 0);
        string jobName = subJob != 0 && tables != null ? tables.JobNameOrEmpty(subJob) : "";
        int partySize = 0, partyMax = 0;
        if (dungeonRoomId > 0)
        {
            var activeParty = partyBook ?? live?.Party;
            partySize = activeParty is { IsInParty: true } p && p.Members.Count > 0 ? p.Members.Count : 1;
            var room = tables?.DungeonRooms?.GetRoom((uint)dungeonRoomId);
            partyMax = room != null ? (int)room.GetMaxUserCount((uint)partySize) : Math.Max(partySize, 4);
            if (partyMax < partySize) partyMax = partySize;
        }
        DiscordPresence.SetField(mapId, mapName, dungeonRoomId, dungeonName, level, jobName, partySize, partyMax);
    }

    static string ArgField()
    {
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.FIELD) return args[i + 1];
        return null;
    }

    /// <summary>
    /// CUIService::FUN_141adba40 (@0x141adba40, uiservice.cpp:1346-1360): on field entry, feeds UISystemText::ShowMessage
    /// with type 7 (<see cref="Ms2.Ui.Hud.SystemTextController.FieldName"/>) when the field's &lt;ui fieldName&gt; is
    /// non-zero and no cinematic sub-scene (0x6200041 / 0x620007f) is active, using the house name if non-empty else the
    /// map name (CubeMapInformationService::FUN_1410c3330, cubemapinformationservice_3.cpp:1602).
    /// </summary>
    internal void ShowFieldNameOnEntry()
    {
        if (!fieldNamePending) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != null && !live.FieldEntryAnswered) return;
        fieldNamePending = false;
        if (SystemText == null || assets == null) return;
        FieldData fd = null;
        try
        {
            fd = live?.FieldId is int fid && fid != 0
                ? FieldData.FindById(assets.Packs, fid)
                : FieldData.FindByXBlock(assets.Packs, xblock);
        }
        catch (Exception e) { GD.PushWarning("field name data: " + e.Message); }
        int fieldNameId = fd?.FieldNameId ?? 0;   // CUIService::GetFieldNameId returns 0 when !spField (uiservice.cpp:1489)
        string mapName = fd != null ? (GameTables.Shared(assets.Packs, assets.Language).MapName(fd.Id) ?? "") : "";
        int subScene = MovieLayerHost.Layers.CurrentSubScene;
        if (live?.Guide?.World.SubSceneId is int gs && Ms2.Ui.Hud.SystemTextController.SuppressesFieldNameSubScene(gs))
            subScene = gs;
        SystemText.ShowFieldNameOnEntry(fieldNameId, subScene, Ms2.Ui.AddressTable.FieldHouseName(live?.CubeMap, ApartmentTexts), mapName);
    }

    /// <summary>The common strings by key for the global client's apartment addresses; null on Korean data, which has none.</summary>
    Func<string, string> ApartmentTexts => LobbyFeatures.RegionOf(assets.Packs) == 2 ? hudModel.Tables.Common : null;

    /// <summary>
    /// The map's name, which the minimap shows where the field has no house name: WorldService m_290, which the field load sets to the mapname string of the map id
    /// (CStringTable::FUN_141811980(3, mapId), worldservice_1.cpp:3317). A map id the table lacks, or a table that cannot be
    /// read, gives an empty string (stringtable.cpp FUN_141811980: the failed Lookup leaves the text empty).
    /// </summary>
    string MapName()
    {
        try
        {
            var fd = FieldData.FindByXBlock(assets.Packs, xblock);
            if (fd != null && GameTables.Shared(assets.Packs, assets.Language).MapName(fd.Id) is { } n)    // the shared table, built once per data set
                return n;
        }
        catch (Exception e) { GD.PushWarning("map name: " + e.Message); }
        return "";
    }

    Player FindPlayer(Node n)
    {
        if (n is Player p) return p;
        foreach (var c in n.GetChildren()) { var f = FindPlayer(c); if (f != null) return f; }
        return null;
    }

    static Vec3 ToMs2(Vector3 g) => new(g.X, -g.Z, g.Y);

    /// <summary>
    /// UIMinimapDialog::GetPlayerHeading, the rotation RefreshPlayer gives the player entity's m_arrow (its art points east, to
    /// the right of the dot): FUN_14166dad0((0, -1, 0), side) - vfunc_20().z + 90, with side = -dir x Z and dir the camera
    /// mode's rotation (MyPC::vfunc_67 / Ridee: m_posBF4 = camera m_setting.m_18) rebuilt and flattened (PCBase::vfunc_67).
    /// For the target camera that is the horizontal view direction (-sin yaw, -cos yaw), which works out to
    /// 270 - yaw - rot.z: 270 (up) while the player faces away from the camera, turning with the camera. rot.z is the
    /// ridee's while riding.
    /// </summary>
    static float PlayerHeading(float cameraYawDeg, float rotZ) => Mathf.PosMod(270f - cameraYawDeg - rotZ, 360f);

    Field field;
    static Field FindField(Node n)
    {
        if (n is Field f) return f;
        foreach (var c in n.GetChildren()) if (FindField(c) is { } r) return r;
        return null;
    }

    // ---- chat: uimessengerdialog and uigroupmessengerbrowser, run from their movies ------------------------------------

    /// <summary>
    /// The send of a line typed without a session. The client has no offline mode: its own line reaches the chat log only
    /// through the server's chat echo (0x1D, OnUserChat). Offline the HUD gives the line that echo straight away: the
    /// request's kind as the type and the local player as the speaker; a whisper sent (kind 4) names its target instead,
    /// as its line (ChatHtml string 0x674) does.
    /// </summary>
    void OfflineChat(Ms2.Net.Packets.UserChatRequest chat)
    {
        var pc = hudModel.Player;
        string name = chat.Kind == 4 ? chat.Target ?? "" : pc.Name ?? "";
        ChatLog.OnUserChat(new Ms2.Net.Packets.ChatMessage(0, 0, name, false, 0, chat.Message ?? "", chat.Kind, false, pc.Gender,
            chat.Kind == 4 ? chat.Target ?? "" : "", chat.Value, 0, 0));
    }

    /// <summary>LoadDefaultWindows (:3149): table/default/DefaultMessenger&lt;i&gt;.xml as messengerdialog&lt;i&gt;.xml.</summary>
    static List<(System.Xml.Linq.XDocument Doc, string Name)> DefaultMessengerFiles(IReadOnlyList<System.Xml.Linq.XDocument> docs)
    {
        var r = new List<(System.Xml.Linq.XDocument, string)>(docs.Count);
        for (int i = 0; i < docs.Count; i++) r.Add((docs[i], $"messengerdialog{i}.xml"));
        return r;
    }

    /// <summary>
    /// UIMessengerBrowser::LoadDefaultWindows (uimessenger.cpp:3149): a chat window (UIMessenger) per
    /// table/default/DefaultMessenger&lt;i&gt;.xml, named messengerdialog&lt;i&gt;.xml, first load; then UIGroupMessengerBrowser,
    /// the group chat bar, all over the shared log (<see cref="ChatLog"/>). LoadWindows (:3689) reads the character folder's
    /// saved windows first (<see cref="Ms2.Ui.Hud.MessengerBrowser.SavedWindows"/>); the defaults load only when none do. A line
    /// typed is shown when it comes back as the chat packet (0x1d, <see cref="Ms2.Ui.Hud.MessengerBrowser.OnUserChat"/>, wired
    /// with the system text); SendChat (:4208) only sends it.
    /// The log's other lines: the welcome line (UISceneGame::vfunc_48, uiscenegame.cpp:187: s_msg_chatting_welcome, or
    /// s_msg_chatting_welcome_pubtest2 while the public test game event runs; game events are not modelled, so the plain
    /// one), the system notices' copies (<see cref="SystemNotice"/>) and the new items of a live session (ItemInventory mode
    /// 7 -> the item event dispatcher's vfunc_4, uiitemenchantdialog.cpp:2146 -> UIMessengerBrowser::vfunc_5). Of mode 7
    /// (scenestategame.cpp:2836) the item's name (FUN_140529500, only read for a score's title) is left out; MyPC's cube gate
    /// (FUN_141527eb0: m_n15e4, the cube responses 0x20 / 0x21) holds the line back inside the item book
    /// (<see cref="Ms2.Net.Packets.ItemBook.Hold"/>).
    /// </summary>
    void ApplyCombatOptions()
    {
        playerInfo?.SetExpiringPulse(Settings.BuffExpiringPulse);
        TargetBar?.SetExpiringPulse(Settings.BuffExpiringPulse);
        TargetBar?.SetBuffFilterOverride(Settings.BossDebuffFilter);
        TargetBar?.SetHpFormat(Settings.BossHpFormat);
        EnsureQuickSlotFeedback();
    }

    static void OnNameCalled(int type, string sender) => TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.ChatName, sender);

    void ApplyChatOptions()
    {
        ChatLog.SetTimestampMode(Settings.ChatTimestamps);
        ChatLog.CopyEnabled = Settings.ChatCopy;
        ChatLog.SetWebLinks(Settings.ChatWebLinks);
        ChatLog.SetNameMark(Settings.ChatNameMark);
        EnsureChatFileLogger();
    }

    void EnsureChatFileLogger()
    {
        if (ChatLog.FileLogger == null && Settings.ChatLogFile)
            ChatLog.FileLogger = new Ms2.Ui.Hud.ChatFileLogger(ProjectSettings.GlobalizePath("user://chatlogs"));
        if (ChatLog.FileLogger != null)
            ChatLog.FileLogger.Enabled = Settings.ChatLogFile;
    }

    void Chat(Control ui)
    {
        ChatLog.TimestampMode = Settings.ChatTimestamps;
        ChatLog.CopyEnabled = Settings.ChatCopy;
        ChatLog.SetWebLinks(Settings.ChatWebLinks);
        ChatLog.SetNameMark(Settings.ChatNameMark);
        EnsureChatFileLogger();
        ChatLog.OpenCopyMenu = (x, y, line) => EnsurePopupMenu().OpenForCopyLine(x, y, line);
        Settings.ChatOptionsChanged -= ApplyChatOptions;
        Settings.ChatOptionsChanged += ApplyChatOptions;
        if (messengers.Count == 0)
        {
            ChatLog.Model = hudModel;
            ChatLog.Checker = CommunityChecker();      // CommonString::GetChecker: the chat masks and the whisper target check
            ChatLog.ServerBanWords = () => Ms2Godot.Net.LiveSession.Instance?.BanWords;
            ChatLog.WorldChatRate = () => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.WorldChatRate ?? 0;       // GetWorldChatMeratCost's rate
            ChatLog.ChannelChatRate = () => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.ChannelChatRate ?? 0;   // GetChannelChatMeratCost's rate
            if (Ms2Godot.Net.LiveSession.Instance == null) ChatLog.SendPacket = OfflineChat;
            HookChatEmoticon();
            if (PhoneChatReady()) phoneChat = NewPhoneChat();      // before the windows: they are its tabs
            var saved = Ms2.Ui.Hud.MessengerBrowser.SavedWindows(CharacterFolder.ForChosen());
            var docs = saved.Count > 0 ? saved : DefaultMessengerFiles(hudModel.Tables.DefaultMessengers);
            foreach (var (doc, file) in docs)
            {
                var c = new MessengerController(doc, file, true, ChatLog);
                WireMessengerItemPreview(c);
                messengers.Add((NewChatView(c), c));
            }
            ChatLog.WindowCreated += OnMessengerCreated;
            ChatLog.WindowClosed += OnMessengerClosed;
            WireTalkPanelSetting();
            groupBrowser = NewGroupBrowser();
            groupMessenger = NewGroupBrowserView();   // its load opens the joined chats' windows
            if (!welcomeShown)
            {
                ChatLog.AddSystemLine(hudModel.Tables.Common("s_msg_chatting_welcome"), Ms2.Ui.Hud.TalkKind.SystemNotice);
                welcomeShown = true;
            }
            if (Ms2Godot.Net.LiveSession.Instance is { } live)
            {
                // mode 7 (scenestategame.cpp:2836): a cash item's material sound (PlayItemSound), then the item hub's new item line
                Action<long, int> onNew = (uid, count) =>
                {
                    if (live.Items.Get(uid) is not { } e || Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) is not { } item) return;
                    if (item.Data?.IsCashItem == true) PlayItemSound(item.Data);
                    ChatLog.AddItemLine(item, (uint)count);
                    live.AutoEquip.OnNewItem(item);   // :2856-2860 with feature 0xe8: an equipment item to FUN_140a66ae0
                    if (Ms2Godot.Net.LiveSession.LiveCheck)
                        GD.Print($"live: new item {item.ItemId} uid {uid}: auto-equip pending {live.AutoEquip.PendingItem}, queued {live.AutoEquip.QueuedCount}");
                };
                live.Items.NotifiedNew += onNew;
                live.GameRuleSales.ChatSaleChanged += ChatLog.RebuildSubjectLists;     // UIMessenger::FUN_141a0f550
                // FurnishingStorage mode 5 (scenestategame.cpp:2771-2785): the furnishing storage's obtained notice, the same line
                var unwatchFurnishing = ChatLog.WatchFurnishing(live.Furnishing);
                // UGC modes 0x0d-0x10 (ugcmanager_4.cpp:3663-3667, :3691-3693): update the active upload viewer's item uid
                // (m_spViewer->vfunc_12), then an open item design dialog shows its rename box (or blueprint dialog its result box)
                Action<byte, Ms2.Net.Packets.EquipItem> onItemLook = (mode, e) =>
                {
                    ugc?.OnItemLookChanged(e.Uid);
                    if (ugcItemEdit is not { IsClosed: false } d || Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) is not { } item) return;
                    d.ShowRenameBox(item);
                };
                Action<Ms2.Net.Packets.EquipItem> onBlueprintLook = e =>
                {
                    if (blueprintCreate is not { IsClosed: false } d || Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) is not { } item) return;
                    d.OnItemEditComplete(item);
                };
                live.UgcItemLookApplied += onItemLook;
                live.UgcBlueprintLookApplied += onBlueprintLook;
                var unwatchAutoEquip = WatchAutoEquip(live);
                // OnItemInventory's answers (scenestategame.cpp:2951-3027): mode 0xd's error, mode 0xa's expand done, and mode 0xc's
                // expand effect while the inventory is open
                Action<int, int, int> onError = (code, id, value) => ShowItemAnswer(Ms2.Net.Packets.ItemInventoryAnswer.Error(code, id, value));
                Action onExpandDone = () => ShowItemAnswer(Ms2.Net.Packets.ItemInventoryAnswer.ExpandDone);
                Action<int> onExtraSlots = _ => { if (inventory != null && !inventory.IsClosed) inventory.PlayExpandEffect(); };
                live.Items.ErrorReceived += onError;
                live.Items.ExpandCompleted += onExpandDone;
                live.Items.ExtraSlotsSet += onExtraSlots;
                // mode 3's dialog tab (scenestategame.cpp:2919): Unk_BreakDialog finds the dialog with no vfunc_55 check, and a
                // closed dialog stays (UIDialog::vfunc_67 only marks it closed), so a closed inventory answers its last tab
                Func<int?> selectedTab = () => inventory?.View?.Tab;
                live.Items.SelectedTab = selectedTab;
                unwatchNewItems = () =>
                {
                    unwatchAutoEquip();
                    unwatchFurnishing();
                    live.Items.NotifiedNew -= onNew;
                    live.GameRuleSales.ChatSaleChanged -= ChatLog.RebuildSubjectLists;
                    live.UgcItemLookApplied -= onItemLook;
                    live.UgcBlueprintLookApplied -= onBlueprintLook;
                    live.Items.ErrorReceived -= onError;
                    live.Items.ExpandCompleted -= onExpandDone;
                    live.Items.ExtraSlotsSet -= onExtraSlots;
                    if (live.Items.SelectedTab == selectedTab) live.Items.SelectedTab = null;
                };
            }
        }
        foreach (var (m, _) in messengers) ui.AddChild(m);
        ui.AddChild(groupMessenger);
        foreach (var (m, _) in groupWindows) if (m.GetParent() == null) ui.AddChild(m);
    }

    /// <summary>A window the browser made for a detached tab (CreateWindowWithTabs): its movie joins the chat layer.</summary>
    void OnMessengerCreated(Ms2.Ui.Hud.MessengerController c)
    {
        WireMessengerItemPreview(c);
        var m = NewChatView(c);
        messengers.Add((m, c));
        GD.Print($"chat: window {c.Name} load={m.Loaded} with {c.Tabs.Count} tab(s)");
        if (messengers.Count > 0 && messengers[0].Movie.GetParent() is { } layer) layer.AddChild(m);
    }

    /// <summary>A window CloseEmptyWindow closed: its movie goes.</summary>
    void OnMessengerClosed(Ms2.Ui.Hud.MessengerController c)
    {
        int i = messengers.FindIndex(x => x.Side == c);
        if (i < 0) return;
        var m = messengers[i].Movie;
        messengers.RemoveAt(i);
        m.Host.Unload();
        m.QueueFree();
    }

    GroupMessengerBrowserController groupBrowser;
    InviteGroupDialogController groupInvite;
    MovieDialog groupInviteMovie;
    bool GroupInviteOpen => groupInviteMovie != null && !groupInvite.IsClosed;

    /// <summary>CUIService::OpenDialog(0x4e90) from a group window's OnShowInviteDialog: the invite dialog's movie.</summary>
    void OpenGroupInvite()
    {
        if (GroupInviteOpen) { groupInvite.RefreshUserList(); return; }
        if (groupInviteMovie != null) { groupInviteMovie.Host.Unload(); groupInviteMovie.QueueFree(); groupInviteMovie = null; }
        groupInviteMovie = new MovieDialog(assets, groupInvite, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"groupchat: invite dialog load={groupInviteMovie.Loaded} (chat {groupInvite.GroupId})");
        uiRoot.AddChild(groupInviteMovie);
    }

    /// <summary>The invite dialog's vfunc_13: its Enter (UIDialog's Escape is the key walk's).
    /// Only the main Return key (WasKeyPressed(0x1c), DIK_RETURN), not the keypad's (key id 0x6a), as the chat windows.</summary>
    bool GroupInviteKeys(InputEventKey k)
    {
        if (!GroupInviteOpen || !ViewShown(groupInviteMovie)) return false;
        return groupInvite.OnKey(k.Keycode == Key.Enter);
    }
    readonly List<(MovieDialog Movie, GroupMessengerController Side)> groupWindows = new();
    bool groupChatFixture;

    /// <summary>
    /// UIGroupMessengerBrowser and CGroupChatManager: the session's group chats (GroupChat 0x8B, sent with 0x4C), or offline
    /// with --groupchat-fixture <see cref="GroupChatFixture"/>'s, else an empty book whose sends are logged. Each window the
    /// browser opens (OpenChatWindow) is its own movie in this HUD's chat layer; an item linked in the chat also goes to the
    /// current group window's input (FUN_141953660).
    /// </summary>
    GroupMessengerBrowserController NewGroupBrowser()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var book = live?.GroupChats ?? new GroupChatBook();
        Func<string> localName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "";
        book.Common = hudModel.Tables.Common;
        book.ShownName = name => hudModel.ShownName(name);
        book.LocalName = localName;
        book.Send = live != null ? live.SendGroupChat : packet => GD.Print($"groupchat: offline, not sent: {packet}");
        book.RefuseInvite = () => GameOptions.AccountCommunity.DisableGroupRequest;   // m_refuseInvite (groupchatmanager.cpp:634)
        book.ChatLimited = () => live?.FieldHasLimitContent(0x100) ?? false;    // groupchatmanager.cpp:566
        book.BlockedMessage = () => live?.Blocks.BlockedMessage(2);     // FindBlockedAction(2), GetBlockActionMessage
        var b = new GroupMessengerBrowserController
        {
            Book = book,
            Names = ChatLog,
            Common = hudModel.Tables.Common,
            LocalName = localName,
            IsBlinded = name => GameOptions.Blind.IsBlocked(0, name),       // QueueTalkLog (uigroupmessenger.cpp:1757)
            CheckName = name => CommunityChecker().CheckTabName(name, out var refused) == 0 ? null : refused ?? "",
            LocalCharacterId = () => live?.CharacterId ?? (groupChatFixture ? PartyFixture.SelfCharacterId : 0),
            SettingsDir = () => GameOptions.Folders()?.Character,
            ProfileImagePath = (id, code) => Ms2Godot.Net.ProfileImageService.Images.Path(id, code, true),
            TickMs = () => (long)Time.GetTicksMsec(),
            PlaySound = key => FieldAudio.Instance?.PlayUi(key),
            ShowSystemNotice = (text, type, log) =>     // ShowSystemNotice, as the user chat's (WireUserChat)
            {
                SystemText?.ShowMessage(text, type, 0);
                if (log) ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
            },
        };
        // The group windows share the user chat's emoticon state, dialog and sticker send (the chat window's, set when live).
        b.ToggleEmoticonDialog = () => ChatLog.ToggleEmoticonDialog?.Invoke();
        b.ChatEmoticons = ChatLog.ChatEmoticons;
        b.IsEmoticonUsable = id => ChatLog.IsEmoticonUsable(id);
        b.SendSticker = sticker => ChatLog.SendSticker?.Invoke(sticker);
        b.OpenMemberPopup = (x, y, account, character, name, history) =>     // OpenMemberPopupMenu (uigroupmessenger.cpp:981)
            EnsurePopupMenu().OpenForGroupMember(x, y, account, character, name, history, hudModel.HasLocalPlayer ? hudModel.Player : null);
        b.OpenWindow = w =>
        {
            WireGroupItemPreview(w);
            var m = NewGroupView(w);
            if (!m.Loaded) { m.QueueFree(); return false; }
            groupWindows.Add((m, w));
            w.Unloaded += () => DropGroupView(w);
            groupMessenger?.GetParent()?.AddChild(m);   // during the browser's own load it is added after it (Chat)
            return true;
        };
        b.FindInviteDialog = () => groupInvite;
        b.OpenDialog = id => { if (id == InviteGroupDialogController.UiId) OpenGroupInvite(); };
        groupInvite = new InviteGroupDialogController(b)
        {
            PartyMembers = () => live?.Party.Members ?? (IEnumerable<Ms2.Net.Packets.PartyMember>)System.Array.Empty<Ms2.Net.Packets.PartyMember>(),
            GuildMembers = () => live?.Guilds.Members ?? (IEnumerable<Ms2.Net.Packets.GuildMember>)System.Array.Empty<Ms2.Net.Packets.GuildMember>(),
            Buddies = () => live?.Buddies.Buddies ?? (IEnumerable<Ms2.Net.Packets.BuddyInfo>)System.Array.Empty<Ms2.Net.Packets.BuddyInfo>(),
            ProfileImagePath = (id, code) => Ms2Godot.Net.ProfileImageService.Images.Path(id, code, true),
        };
        groupInvite.Unloaded += () => { groupInviteMovie?.Host.Unload(); groupInviteMovie?.QueueFree(); groupInviteMovie = null; };
        book.Messenger = () => b;
        ChatLog.GroupLink = b.LinkToCurrent;
        if (live == null && groupChatFixture && hudModel.HasLocalPlayer) GroupChatFixture.Apply(book, hudModel.Player);
        return b;
    }

    Action unwatchNewItems;

    /// <summary>An ItemInventory answer shown as OnItemInventory shows it: a message box, the system notice (FUN_141275260(id, 1, 1)),
    /// or for error 0x22 the meret purchase dialog (CUIService::FUN_141add1f0), then its system sound.</summary>
    void ShowItemAnswer(Ms2.Net.Packets.ItemInventoryAnswer a)
    {
        string text = Ms2.Ui.Hud.InventoryController.ShowAnswer(a, hudModel.Tables,
            t => MessageBoxQueue.ShowMessageBox(t, 0, null, ""), SystemNoticeText, LackMeratAsk);
        // every answer sound has a systemsound.xml row and event on KMS and GMS2 (ShopSoundSweepTests); not played = the event
        // limit or no free UI player, where the client's PlaySystemSound plays nothing too
        if (a.Sound != null && FieldAudio.Instance?.PlayUi(a.Sound) != true && Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"inventory: system sound {a.Sound} is not played");
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"inventory: answer {a.Kind} 0x{a.StringId:x}{(a.Key != null ? " " + a.Key : "")} \"{text}\"");
    }

    /// <summary>PlayItemSound (@0x1414047c0, invenslot.cpp:417): the item's material sound (GetMaterialSoundName) from
    /// "ms2sound/sound/item", not placed (no transform), at volume 1.</summary>
    void PlayItemSound(Ms2.Ui.Items.ItemData data)
    {
        if (hudModel.Tables.Items.MaterialSoundEvent(data) is not { } ev) return;
        // every uiMaterialSound row and the no-material sound is an event on KMS and GMS2 (ShopSoundSweepTests): not played =
        // the event limit, where the client plays nothing too
        if (FieldAudio.Instance?.PlayEvent(ev) != true && Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"inventory: item sound {ev} is not played");
    }

    /// <summary>HandleDestroyItemButton's sound (uimessagebox.cpp:1365-1374): GetDefaultUiMaterialSound at the local player's
    /// position (effect kind 1).</summary>
    void PlayDestroySound()
    {
        if (player == null) player = FindPlayer(this);
        if (player == null) return;
        string ev = Ms2.Ui.Items.ItemDataTable.SoundGroup + "/" + Ms2.Ui.Items.ItemDataTable.DefaultUiMaterialSound;
        bool played = FieldAudio.Instance?.PlayEventAt(ev, player.GlobalPosition) == true;
        if (!played || Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"inventory: destroy sound {ev} {(played ? "played" : "is not played")}");
    }

    const int PickupAction = 0x493e3;   // the "get" action (MyPC::FUN_141530db0's IsActionKeyDown)

    /// <summary>
    /// The drops' pickup key as held state: a press or release of a key bound to the "get" action sets it, so the drop layer asks a
    /// bool each frame instead of walking the key table. The client reads it through Unk_PCMove::IsActionKeyDown (@0x141682fe0), a
    /// level read that gives nothing while Unk_PCMove::FUN_141683ef0 (@0x141683ef0) refuses (input held, a state flag, the
    /// owner's stun): that gate is the reader's (the drop layer's GetKeyDown, the mount's RunX, StateSwimDash), so the level is
    /// kept here whatever holds then. A key held from before a stun counts again once it ends, and does not pick up during it.
    /// The keyboard's level is kept apart from the pad's (<see cref="PadHeldActions"/>): the live state is either one held.
    /// </summary>
    void TrackPickupKey(InputEvent e)
    {
        if (e is not InputEventKey { Echo: false } k) return;
        if (k.Pressed && !Ms2Godot.Movement.MoveInput.IsAppActive) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        foreach (int dik in hudModel.Keys.KeysOfAction(PickupAction))
            if (EventIsKey(k, dik)) { keyPickupHeld = k.Pressed; live.PickupKeyHeld = k.Pressed || padPickupHeld; break; }
        // the attack key the same way, for the own mount's RunX (Ridee::UpdateRunEffects' IsActionKeyDown(0x49401))
        foreach (int dik in hudModel.Keys.KeysOfAction(AttackAction))
            if (EventIsKey(k, dik)) { keyAttackHeld = k.Pressed; live.AttackKeyHeld = k.Pressed || padAttackHeld; return; }
    }

    const int AttackAction = 0x49401;

    /// <summary>A live check's look at each key the scene gets, before its own dispatch (the fade away step casts on the
    /// right key's press, in the same frame as the press). Null outside the live steps.</summary>
    internal static System.Action<InputEvent> ScriptedInput;

    /// <summary>The scene's keys: the chat windows first, then the dialogs, then the own casts.</summary>
    public override void _Input(InputEvent e)
    {
        var vp = GetViewport();   // taken before the dispatches, which can change the scene
        PadFocusInput(e);
        if (TouchInputEvent(e, vp)) return;   // a finger on the touch controls (HudScene.Touch)
        bool padActive = e is InputEventJoypadButton { Pressed: true }
            || (e is InputEventJoypadMotion jm && (jm.Axis is JoyAxis.TriggerLeft or JoyAxis.TriggerRight
                ? Ms2.Ui.GamePadKeys.AnalogDown(jm.AxisValue)
                : Mathf.Abs(jm.AxisValue) >= Ms2.Ui.PadInput.DeadZone));
        if (padActive && Ms2Godot.Movement.MoveInput.IsAppActive)
        {
            if (!FrontEndPadLayer.InTree && FrontEndPadLayer.Instance == null)
                FrontEndPadLayer.Ensure(this);
            if (Ms2Godot.Movement.PadPoll.Enabled && Ms2Godot.Movement.PadPoll.NoteActivity(e.Device))
                hudModel?.Keys?.LoadDefaultPadKeysIfUnset(GameOptionHost.DetectPadKind(PadFeature()));
        }
        if (MouseKeyInput(e)) return;   // a mouse key button (the middle and side buttons) reads as a key first (HudScene.MouseKeys)
        ScriptedInput?.Invoke(e);
        // the held-state trackers see every key, also while the debug item browser is open: a release that arrives then
        // must not leave the pickup or the left Ctrl held after the window closes
        TrackKeySides(e);     // first: the held reads below and in the frame read the sides it keeps
        if (PhotoModeActive || Ms2.Ui.InputBlock.PhotoModeActive)
        {
            // Single keyboard choke point while Photo Mode is active: only scene hotkeys (Photo Mode toggle, Ctrl+T,
            // Ctrl+U, Ctrl+Alt+U, screenshot) and Escape exit run, ahead of any hidden open dialog, chat, minimap,
            // fishing, pickup, camera edit, pad menu, or cast handler. Mouse motion/wheel stay unhandled for Field.
            if (e is InputEventKey pmKey)
            {
                if (pmKey.Pressed && !Ms2Godot.Movement.MoveInput.IsAppActive) return;
                bool sceneHandled = pmKey.Pressed && !pmKey.Echo && SceneGameHotkey(pmKey);
                var action = Ms2.Ui.Hud.PhotoModeState.DecideKeyInput(true, pmKey.Pressed, pmKey.Echo,
                    pmKey.Keycode == Key.Escape, sceneHandled);
                if (action == Ms2.Ui.Hud.PhotoModeKeyAction.ExitOnEscape) ExitPhotoModeOnEscape();
                if (action != Ms2.Ui.Hud.PhotoModeKeyAction.PassThrough && IsInstanceValid(vp)) vp.SetInputAsHandled();
            }
            return;
        }
        TrackPickupKey(e);
        TrackFishingKey(e);   // UIFishingFloatDialog::vfunc_13: the float game's action key
        MinimapKey(e);        // UIMinimapDialog::vfunc_13: the held minimapExtendView action (Tab)
        TriggerEditorKey(e);  // UITriggerEditorDialog::vfunc_13: Tab folds/unfolds the trigger editor
        CameraEditInput(e);   // UICameraEditDialog's mouse slots (the beauty shop's turn); leaves the event unhandled
        ItemDragMouse(e);     // the edit item's drag on the avatar (CItemCustomizeController reads the mouse itself)
        // Unfocused key presses do not trigger hotkeys/dialogs/casts (MS2InputService g_bAppActive == 0);
        // key releases already passed through the held-state trackers above.
        if (e is InputEventKey { Pressed: true } && !Ms2Godot.Movement.MoveInput.IsAppActive) return;
        if (DebugInfoKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }
#if MS2_DEVTOOLS
        // The debug item browser: Pause/Break toggles it, and while it is open the HUD's hotkeys stay out of its way (typing
        // in its search box is a Godot text control, so the movie keys are already gated by UiFocus.IsTyping; Escape
        // closes it; CreativeMenu.HookMovement keeps the move keys from walking the field). Neither path marks the event
        // handled, so the menu's own Controls still see it.
        if (CreativeMenu.ToggleKey(e)) { vp.SetInputAsHandled(); return; }
        if (CreativeMenu.IsOpen)
        {
            if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) { CreativeMenu.Current.Close(); vp.SetInputAsHandled(); }
            return;
        }
#endif
        // under a field move's loading screen (Ms2.Ui.FieldMoveCover) or without a connection no hotkey opens a dialog; the message box's keys are
        // its own layer's (MessageBoxLayer), which saw them first
        if (Ms2.Ui.InputBlock.SceneHeld)
        {
            if (e is InputEventKey) vp.SetInputAsHandled();
            return;
        }
        if (GamePadMenuInput(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // UIGamePadMenuDialog::vfunc_13
        if (TalkPanelSettingKeys(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // UITalkPanelSettingDialog::vfunc_13
        if (e is InputEventKey { Pressed: true } imeKey && As3View.ImeComposing && !(imeKey.Keycode == Key.None && imeKey.Unicode != 0))
        {
            if (IsInstanceValid(vp)) vp.SetInputAsHandled();
            return;
        }
        ReturnCharacter(e);
        CubePaletteBackspaceKey(e);
        if (CubePaletteEnterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // ahead of the chat's Return (HudScene.CubePalette)
        if (StoreEnterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // ahead of the chat's Return (HudScene.Storage)
        if (TradeEnterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // the same for the mesos typed into the trade window
        if (QuestSearchEnterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // the same for the quest journal's search
        if (CommunityEnterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // and for a name or a note of the friends window
        if (CommunityLetterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }
        if (WorldMapEnterKey(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // and for the world map's
        // the talk's number keys pick a choice (NpcTalk.ChoiceKey) ahead of the quick slots, never while text is typed
        if (e is InputEventKey choiceKey && !Ms2.Ui.InputBlock.TextFieldFocused() && !UiFocus.IsTyping
            && !AnyChatInputActive()
            && World.NpcTalk.Current?.ChoiceKey(choiceKey) == true) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }
        if (ChatKeys(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }
        if (CartoonKeys(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // the story book's page keys (HudScene.CartoonBook)
        if (DialogKeys(e))
        {
            if (partyDpsCastThrough) { partyDpsCastThrough = false; CastKeys(e); }   // Ctrl+Q also casts Q (HudScene.PartyDps)
            if (IsInstanceValid(vp)) vp.SetInputAsHandled();
            return;
        }
        if (GlideKeyExit(e)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }   // StateGlide's vfunc_37 exit
        if (e is InputEventKey obsKey && !UiFocus.IsTyping && !Ms2.Ui.InputBlock.TextFieldFocused() && HandleStateObserverKey(obsKey)) { if (IsInstanceValid(vp)) vp.SetInputAsHandled(); return; }
        if (stateObserver.Active) return;
        // StateHold::vfunc_8 polls the keys (State::vfunc_8) before its hold attack (FUN_1417cce10) on the hold it ran in
        int holdId = player?.HoldTargetId ?? 0;
        string holdNode = holdId != 0 ? player.HoldNode : null;
        bool cast = CastKeys(e);
        if (HoldAttackPress(e, holdId, holdNode)) cast = true;
        if (cast && IsInstanceValid(vp)) vp.SetInputAsHandled();   // the attack and quick slot keys (HudScene.Cast)
    }

    /// <summary>Return reaches the field with the focus as a character of its own (the window's WM_CHAR), once the windows had the key: some
    /// take it, and a letter's text needs its line breaks. With Ctrl or Alt it is no such character.</summary>
    static void ReturnCharacter(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Enter or Key.KpEnter, CtrlPressed: false, AltPressed: false } && !UiFocus.IsTyping
            && As3View.FocusedInputField(out _) is { multiline: true })
            Callable.From(static () => { if (As3View.FocusedInputField(out var view) != null) view.Player.TypeReturn(); }).CallDeferred();
    }

    /// <summary>
    /// UIMessenger::vfunc_13 (uimessenger.cpp:810), the window's keys while it is shown: Return (DIK_RETURN) and Escape go
    /// to the controller, which returns whether it used them (an unfocused input leaves Escape to the rest). While its
    /// input has the focus the other keys go to that movie, as Scaleform sends keys to the movie with the focus.
    /// </summary>
    bool ChatKeys(InputEvent e)
    {
        if (e is not InputEventKey k) return false;
        foreach (var (m, c) in messengers)
            if (ChatKey(k, m, c.OnKey, () => c.InputActive, c.Name) is { } used) return used;
        foreach (var (m, c) in groupWindows.ToArray())     // UIGroupMessenger::vfunc_13 (:523), the same keys
            if (ChatKey(k, m, c.OnKey, () => c.InputActive, c.Name) is { } used) return used;
        return false;
    }

    /// <summary>True when the movie is live, loaded, and its As3View is visible in the scene tree.</summary>
    static bool ViewShown(MovieDialog m) => MovieDialog.IsViewShown(m);

    /// <summary>
    /// One chat window's turn at a key: null passes it to the next window. A Return the window does not take while its
    /// input has the focus is kept from the movie, and logged with the window's name, the current window and whether a
    /// Godot text control has the focus, so a run shows why a typed line stayed.
    /// </summary>
    static bool? ChatKey(InputEventKey k, MovieDialog m, Func<int, bool, bool> onKey, Func<bool> inputActive, string name)
    {
        if (!MovieDialog.IsViewShown(m)) return null;
        // Space with the input focused: the client types it first (the character comes through the window's WM_CHAR to the
        // movie), then vfunc_13's poll (uimessenger.cpp:834) runs FUN_141a14600 on the trimmed text, and SubjectChanged takes the
        // command word "and the space after it" off the line. Its return 1 only stops the other key handlers (the jump).
        if (k.Pressed && !k.Echo && !UiFocus.IsTyping && k.Keycode == Key.Space && inputActive())
        {
            m.Player.Key(As3View.FlashKeyCode(k.Keycode), (uint)k.Unicode, true, k.ShiftPressed, k.CtrlPressed, k.AltPressed);
            onKey(MessengerController.DikSpace, false);      // the command typed so far (FUN_141a14600)
            return true;
        }
        if (k.Pressed && !k.Echo && !UiFocus.IsTyping)
        {
            if ((k.Keycode == Key.Enter && onKey(MessengerController.DikReturn, false))
                || (k.Keycode == Key.Escape && onKey(DikEscape, true))
                || (k.Keycode == Key.Up && onKey(MessengerController.DikUp, false))        // the input history (FUN_141a13c20)
                || (k.Keycode == Key.Down && onKey(MessengerController.DikDown, false))
                || (k.Keycode == Key.Tab && onKey(MessengerController.DikTab, false))       // the next target (FUN_141a14760)
                || (IdOfKey(k) is var dik and not 0 && onKey(dik, false)))   // the whisper action key
                return true;
        }
        if (IsMousePseudoKey(k.PhysicalKeycode)) return null;     // a mouse key button is no typed key: the chat does not take it (it reaches the camera and the field)
        if (!inputActive()) return null;
        if (k.Keycode is Key.Enter or Key.Escape)
        {
            if (k.Keycode == Key.Enter && k.Pressed && !k.Echo)
                GD.Print($"chat: Return not taken by {name} with its input focused (current window {ChatLog.GetCurrentName()}, Godot text focus {UiFocus.IsTyping})");
            return true;
        }
        uint code = As3View.FlashKeyCode(k.Keycode);
        if (code == 0 && k.Unicode == 0) return true;
        m.Player.Key(code, k.Pressed ? (uint)k.Unicode : 0, k.Pressed, k.ShiftPressed, k.CtrlPressed, k.AltPressed);
        return true;
    }

    const int DikEscape = 1;

    /// <summary>
    /// The scene's action keys and an open dialog's Escape, while nothing takes typing. UISceneGame::vfunc_13 runs the
    /// action keys (IsActionKeyPressed 0x61a87, the quest log, action 400007: key 38, L; the inventory, action 400001: key 23, I;
    /// in table/default/defaultkey.xml) through CKeyTable::FUN_14142b300, which toggles the dialog (keytable.cpp: case 400007,
    /// ToggleDialog(0x4e3e); case 400001, ToggleDialog(0x4e2d)).
    /// UIDialog::vfunc_13: Escape closes an open dialog (vfunc_69 -> vfunc_67).
    /// ExecuteActionKey (keytable.cpp:729) runs an action only when CKeyTable::FUN_141431fc0 (@0x141431fc0, :2620) lets it:
    /// not while FUN_14116d7a0(0xf) holds input back, so a focused text field of a movie (CUIService::IsTextFieldFocused)
    /// keeps the toggles off and its letters go to the field. A dialog's own Enter and Escape (its vfunc_13) do not ask it.
    /// </summary>
    bool DialogKeys(InputEvent e)
    {
        InstrumentKeyEvent(e);
        if (e is InputEventKey { Pressed: false } up && OptionKeyUp(up)) return true;
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return false;
        // UISwfEntityManager::FUN_1422d1c20 (uiswfentitymanager.cpp:301, :317): skip dialog keys while OS IME composition is active
        if (As3View.ImeComposing) return true;
        // a Godot text control has the focus: only the walk runs, over the dialogs with m_5c (uiswfentitymanager.cpp:296)
        if (UiFocus.IsTyping) return k.Keycode == Key.Escape && Ms2.Ui.Hud.DialogGates.EscapeKey(MovieDialog.Live, true);
        // the NPC talk scene (0x6200031) holds the field's scene keys: the entity manager's key walk (FUN_1422d1c20,
        // uiswfentitymanager.cpp:332) skips a scene that is not shown, and SetSubScene's vfunc_49 on UISceneGamePlay hid it
        // (UISceneEntity::vfunc_49 clears m_70), so none of its rows runs: vfunc_13's whole shortcut list (uiscenegame.cpp:1195),
        // the Ctrl+Q meter (:1313). The dialog entities are walked before the scenes on their own clip's visibility
        // (UISwfEntity::vfunc_9), not their layer's, so their keys (Enter, Esc and the rest below) go on, as do the
        // CUIService-level Ctrl+P and the message box's.
        bool field = MovieLayerHost.Layers.InFieldScene;
        // UIPopUpMenu::vfunc_13 (uipartydialog.cpp:1874): layer 0 of UISwfEntityManager::FUN_1422d1c20 (walked on vfunc_9() / EntityShown,
        // consistent with DialogGates.EscapeKey and optionDialog Esc; skipped only in SubSceneId.UiHidden)
        if (MovieLayerHost.Layers.CurrentSubScene != SubSceneId.UiHidden && k.Keycode == Key.Escape && !Ms2.Ui.InputBlock.TextFieldFocused() && popupMenu?.EscapeKey() == true) return true;
        // a cut scene movie plays: its pane is asked before the windows it covers, so Esc asks the skip box and closes none of them
        if (k.Keycode == Key.Escape && (Net.LiveSession.Instance?.Movie ?? OfflineCutSceneMovie) is { IsPlaying: true } film
            && Ms2.Ui.Hud.DialogGates.CutSceneMovieKey(MovieDialog.Live, Ms2.Ui.InputBlock.TextFieldFocused(), film.AskExitOnEsc)) return true;
        if (OptionKeys(k)) return true;
        if (SkillCompactKeys(k)) return true;
        if (ClosetOpen && ViewShown(closetMovie) && closet.WaitingForKey && IdOfKey(k) is var closetDik and not 0 && closet.OnKeyInput(closetDik)) return true;
        if (DynamicActionKeys(k)) return true;
        if (CoupleActionKeys(k)) return true;
        PerformanceKeys(k);                                   // CUIService::FUN_141aec690: left Ctrl+P, the key goes on
        if (SceneGameHotkey(k)) return true;                  // UISceneGame::vfunc_13: left Ctrl+T / Ctrl+U / Ctrl+Alt+U / screenshot 0x493ef / photo mode
        if (k.Keycode == Key.Escape && ExitPhotoModeOnEscape()) return true;
        if (MovieLayerHost.Layers.CurrentSubScene == SubSceneId.UiHidden) return false;   // UISceneGameScreenShot::vfunc_13
        if (k.Keycode == Key.Escape && !Ms2.Ui.InputBlock.TextFieldFocused() && minimapSide?.EscapeKey() == true) return true;
        if (field && PartyDpsKeys(k)) return true;
        if (ItemOptionCreateKeys(k, field)) return true;          // UIItemOptionCreateDialog::vfunc_13 Enter/Tab, HandleDebugHotkeys left Ctrl+O
        bool actions = Ms2.Ui.InputBlock.ActionKeys && !observerActionKeysDisabled;   // FUN_141431fc0
        if (WorldMapOpen && ViewShown(worldMap) && k.Keycode == Key.Enter && worldMapSide.EnterKey()) return true;
        if (gameDictionary?.IsClosed == false && ViewShown(gameDictionaryMovie) && k.Keycode == Key.Enter && gameDictionary.EnterKey()) return true;
        if (GameRankingDialog != null && ViewShown(gameRankingMovie) && k.Keycode == Key.Enter && gameRanking.EnterKey()) return true;   // UIGameRankingDialog::vfunc_13
        if (inventory?.IsClosed == false && ViewShown(inventoryMovie) && k.Keycode == Key.Enter && inventory.EnterKey()) return true;
        // UIUGCCubePaletteDialog::vfunc_13 (uiugccubepalettedialog.cpp:863-975): a dialog, so walked before the scene's shortcut
        // list below (uiscenegame.cpp:1386); in the cube mode its keys (LiveSession.CubeKey) are taken before a binding on them
        if (!Ms2.Ui.InputBlock.TextFieldFocused() && Net.LiveSession.Instance is { } cubeLive && cubeLive.CubeKey(k)) return true;
        if (actions && field && FieldShortcutKey(k)) return true;   // keytable.cpp:727 ExecuteActionKey, by the key table's binding
        if (AchieveKeys(k)) return true;
        if (MailSendKeys(k)) return true;
        if (BlackMarketKeys(k)) return true;
        if (MaidKeys(k)) return true;
        if (MarketBillTabKey(k)) return true;
        if (ShopKeys(k)) return true;
        if (GroupInviteKeys(k)) return true;
        if (HomeSummonKeys(k)) return true;
        if (ApartmentKeys(k)) return true;                    // the GMS2 apartment window's own room key (HudScene.Apartment)
        if (CommunityKeys(k)) return true;
        if (PartySearchKeys(k)) return true;
        if (MeratMarketKeys(k)) return true;
        // the other dialogs: each shown one closes on Esc through UIDialog::vfunc_13, the top-most first
        if (k.Keycode == Key.Escape && Ms2.Ui.Hud.DialogGates.EscapeKey(MovieDialog.Live, Ms2.Ui.InputBlock.TextFieldFocused())) return true;
        return false;
    }


    // ---- quest guide: uiquestguidedialog run by its own ActionScript, UIQuestGuideDialog's C++ side as QuestGuideController --

    static readonly Dictionary<long, int> questGuidePages = new();   // UIQuestGuideDialog::m_pageIndex (+0x1d0, uiquesteventlistener.h:123)
    MovieDialog questGuide;
    Ms2.Ui.Hud.QuestGuideController questGuideSide;

    /// <summary>
    /// The quest tracker: its movie with UIQuestGuideDialog's C++ side, over the character's quest state (the quest log's
    /// source, with the shot's --questlog-state) and this field's missions. It is kept across a window relayout.
    /// </summary>
    void Quests(Control ui)
    {
        var log = QuestLogSource();
        if (log == null) return;
        if (questState != null)
        {
            var parts = questState.Split(':');
            log.State = new QuestShotState(questTable, int.Parse(parts[0]), parts[1].Split(',').Select(int.Parse), parts.Length > 2 ? int.Parse(parts[2]) : 0);
        }
        try
        {
            var perf = PerfLog.On && fieldMissions == null ? new PerfLog.Steps("field missions") : null;
            fieldMissions ??= TextTables.Missions.Get(assets.Packs, assets.Language);
            perf?.Step("load");
            perf?.Done();
        }
        catch (Exception e) { GD.PushWarning("field missions: " + e.Message); }
        var meta = fieldMeta;
        var constants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        questGuideInputs = QuestInputs();
        questGuideSide = new Ms2.Ui.Hud.QuestGuideController
        {
            Table = questTable,
            State = log.State,
            Missions = fieldMissions,
            ParentField = f => meta.ParentFields.TryGetValue(f, out int p) ? p : null,
            FieldId = xblockFieldId,
            CharacterId = () => Ms2Godot.Net.LiveSession.Instance?.CharacterId ?? 0,
            SavedPages = questGuidePages,
            GotoButtons = (d, q) => QuestCommon.Buttons(d, q, QuestInputs(), meta, log.State, hudModel.Tables.DungeonRooms),
            LocalTm = Ms2.Net.MsTime.LocalTm,
            FeatureOn = id => id >= 1 && id <= Ms2.Ui.FeatureTable.Names.Length && Ms2.Ui.LobbyFeatures.IsEnabledByName(assets.Packs, Ms2.Ui.FeatureTable.Names[id - 1]),
            PageCount = constants.Int("QuestGuidePageCount", 4),
            MaxCount = constants.Int("QuestGuideMaxCount", 40),
            HasMultiUserRoom = (d, q) => QuestCommon.HasMultiUserRoom(d, q, xblockFieldId, QuestInputs(), hudModel.Tables.DungeonRooms),
            IsTraced = QuestTraced,
            SelectTraced = SelectTracedQuest,
            TraceQuest = r => questNavigator is { } n && n.PlayerPosition() != null ? n.TraceQuestTarget(r) : null,
            CameraHAngle = QuestGuideCameraHAngle,
            Clock = () => (long)Time.GetTicksMsec(),
            ServerTime = () => Ms2Godot.Net.LiveSession.Instance?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            JobGroup = () => Ms2Godot.Net.LiveSession.Instance?.Me.User?.JobCode,
            NpcFields = npc => QuestCommon.NpcFields(meta, log.State, npc),
            NearestMap = (current, maps) => QuestMapGraph.Shared(assets.Packs).Graph.NearestMap(current, maps),
            Stage = () => Ms2Godot.Net.LiveSession.Instance?.Stage,
            MissionName = id => hudModel.Tables.DungeonMissionName(id),
            DungeonGoal = id => hudModel.Tables.DungeonGoal(id),
            CommonText = key => hudModel.Tables.Common(key),
            AllianceSymbol = alliance => hudModel.Tables.Fame.GetSymbol(alliance),
            RememberState = Settings.RememberUtilityPanels,
        };
        questGuideSide.Notice = id => SystemNotice(Ms2.Formats.Text.CommonStringIds.Key(id) ?? "");
        var guideGoto = QuestGoto(() => log.State);
        questGuideSide.Goto += (name, id) => guideGoto.Handle(name, id);
        questGuideSide.StopTracking += id => RequestQuestTracking(questGuideSide.State, id, false);
        questGuideSide.OpenQuest += LinkOpenQuestLog;
        questGuideSide.OpenFieldMission += () => { if (WorldMapOpen) worldMapSide.SetFieldMissionMode(); else OpenWorldMap(fieldMission: true); };
        questGuideModel = NewModel();
        questGuide = NewQuestGuideWindow(questGuideSide);
        ui.AddChild(questGuide);
        WatchQuestGuide(questGuideSide);
        WaitQuestNavigation();
    }

    Action unwatchQuestGuide;
    int questGuideCameraField = -1;
    float questGuideCameraHAngle = 45f;

    /// <summary>WorldService::GetFieldData()'s m_fCameraHAngle: the field's camera hangle, read once per field.</summary>
    float QuestGuideCameraHAngle()
    {
        int id = Ms2Godot.Net.LiveSession.Instance?.FieldId is int f and not 0 ? f : xblockFieldId;
        if (id != questGuideCameraField)
        {
            questGuideCameraField = id;
            try { questGuideCameraHAngle = Ms2.Formats.World.FieldData.FindById(assets.Packs, id)?.Camera?.HAngleDeg ?? 45f; }
            catch (Exception e) { GD.PushWarning("quest guide camera: " + e.Message); questGuideCameraHAngle = 45f; }
        }
        return questGuideCameraHAngle;
    }

    /// <summary>
    /// UIQuestGuideDialog as a UIQuestEventListener: the quest manager's events for each quest packet (questmanager_2.cpp:
    /// 1004-1083) and the quest list's rebuild (CloseQuestDialogs). The tracker's frame empties the queues they fill.
    /// </summary>
    void WatchQuestGuide(Ms2.Ui.Hud.QuestGuideController c)
    {
        unwatchQuestGuide?.Invoke();
        unwatchQuestGuide = null;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var quests = live.Quests;
        Action<int> started = c.OnQuestStarted, progress = c.OnQuestProgress, rewarded = c.OnQuestRewarded, removed = c.OnQuestRemoved,
                    tracking = c.OnQuestTracking;
        Action<int, int> result = c.OnQuestResult;
        Action reloaded = c.QueueRebuild;
        quests.Started += started;
        quests.ProgressUpdated += progress;
        quests.Rewarded += rewarded;
        quests.Removed += removed;
        quests.TrackingChanged += tracking;
        quests.ResultReceived += result;
        quests.Reloaded += reloaded;
        // OnLoadComplete's RegisterHandler(0x100) (uiquesteventlistener.cpp:410), dropped by vfunc_26 (:418)
        Action<Maple2.PacketLib.Tools.ByteReader> missionHandler = c.OnDungeonMissionPacket;
        live.DungeonMissionHandlers.Register(missionHandler);
        // NotifyChangeMyLevel (UIQuestGuideDialog::OnChangeMyLevel, uiquesteventlistener.cpp:692): the status change of the level
        Action<StatusEvent> level = e => { if (e == StatusEvent.Level) c.OnChangeMyLevel(); };
        hudModel.Changed += level;
        // RegisterHandler(0x53) (OnLoadComplete): the party packet, after the party has taken it
        Action<Ms2.Net.Packets.PartyMessage> party = m => c.OnParty(m.Mode);
        live.Party.Applied += party;
        unwatchQuestGuide = () =>
        {
            live.Party.Applied -= party;
            hudModel.Changed -= level;
            quests.Started -= started;
            quests.ProgressUpdated -= progress;
            quests.Rewarded -= rewarded;
            quests.Removed -= removed;
            quests.TrackingChanged -= tracking;
            quests.ResultReceived -= result;
            quests.Reloaded -= reloaded;
            live.DungeonMissionHandlers.Unregister(missionHandler);
        };
    }

    /// <summary>
    /// The quest log key (CUIService::ToggleDialog -> UIDialog::FUN_1419246f0, uidialog.cpp:456): a closed log (vfunc_55)
    /// opens, else it closes (vfunc_67), also while its close tween runs.
    /// </summary>
    void ToggleQuestLog()
    {
        if (questLog == null || questLogSide == null || questLogSide.IsClosed) OpenQuestLog();
        else questLogSide.Close();
    }

    /// <summary>
    /// Opens the quest log: its movie (uiquestdialog) runs its own ActionScript (the translated code when it is built for this
    /// data, else the interpreter) with UIQuestDialog's C++ side (QuestDialogController), which is kept between opens. The
    /// movie is dropped when its close tween ends (OnEndClose -> Unload).
    /// </summary>
    void OpenQuestLog(int focus = 0)
    {
        if (GuideRefusesOpen("QuestDialog")) return;
        DropQuestLog();
        PrepareQuestArt();      // on a worker, while the lists are made here
        if (questLogSide == null)
        {
            if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the quest log runs interpreted");
            var log = QuestLogSource();
            if (log == null) return;
            log.Pinned = questListeners.Pinned;
            log.Focus = focus;      // m_188: the quest this open focuses (OnLoadInit)
            if (questState != null)
            {
                var parts = questState.Split(':');
                log.State = new QuestShotState(questTable, int.Parse(parts[0]), parts[1].Split(',').Select(int.Parse), parts.Length > 2 ? int.Parse(parts[2]) : 0);
            }
            SetWordFeatures();
            questLogSide = new Ms2.Ui.Hud.QuestDialogController
            {
                Log = log,
                Detail = new QuestDetailContext
                {
                    FieldId = xblockFieldId,
                    GuildNpcLevel = Ms2Godot.Net.LiveSession.Instance?.Guilds.NpcLevel(6) ?? 0,
                    LocalTm = Ms2.Net.MsTime.LocalTm,
                    Map = QuestMapGraph.Shared(assets.Packs).Graph,
                    // the player is alive in this field; live, the field entry and the party search (QuestInputs)
                    Buttons = (d, q) => QuestCommon.Buttons(d, q, QuestInputs(), fieldMeta, log.State, hudModel.Tables.DungeonRooms),
                },
            };
            if (questShot != null) (questLogSide.OpenTab, questLogSide.OpenSubTab) = (questShot[0], questShot[1]);
            questLogSide.Unloaded += () => { questLog?.Host.Unload(); questLog?.QueueFree(); questLog = null; };
            questLogSide.RegisterQuest += (id, on) => RequestQuestTracking(questLogSide.Log?.State, id, on);
            // the row's check box asks the tracker first (CanAdd) and shows its limit notice (ShowLimitMessage)
            questLogSide.Guide = () => questGuideSide;
            questLogSide.Notice = id => SystemNotice(Ms2.Formats.Text.CommonStringIds.Key(id) ?? "");
            questLogSide.SendGiveUp += id => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.QuestAbandonRequest(id));
            // onOkSetting (uiquestdialog.cpp:437-461): the flags go to the character's options, an open world map
            // (OnDisplaySettingsChanged) and the minimap (RefreshQuestIconChecks) take them, and the character file is written.
            // The portals' quest masks the client runs too (WorldService FUN_141bd3880) do not read the flags.
            questLogSide.Options = static () => GameOptions.Etc;
            questLogSide.SettingsChanged += () =>
            {
                if (WorldMapOpen) worldMapSide.DisplaySettingsChanged();
                minimapSide?.RefreshQuestIconChecks(GameOptions.Etc);
                GameOptions.SaveCharacterSettings();
            };
            var logGoto = QuestGoto(() => log.State);
            questLogSide.Goto += (name, id) => logGoto.Handle(name, id);
        }
        else
        {
            if (focus != 0 && questLogSide.Log != null) questLogSide.Log.Focus = focus;   // m_188 of the kept log
            questLogSide.Detail.FieldId = xblockFieldId;
            questLogSide.Detail.GuildNpcLevel = Ms2Godot.Net.LiveSession.Instance?.Guilds.NpcLevel(6) ?? 0;
        }
        ShowQuestLog();
    }

    void DropQuestLog()
    {
        if (questLog == null) return;
        questLogSide?.ClearOpened();
        questLog.Host.Unload();
        questLog.QueueFree();
        questLog = null;
    }

    void ShowQuestLog()
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        questLog = OpenQuestMovie(questLogSide);
        GD.Print($"quest log: load={questLog.Loaded} in {t.ElapsedMilliseconds} ms, compiled bodies {Ms2.Avm2.GeneratedCode.Count}");
        uiRoot.AddChild(questLog);
    }

    /// <summary>A click on the quest's row (the row the client's getIndex gives, ScrollToQuest), as the player selects it.</summary>
    void ClickQuest(int id)
    {
        if (questLog == null) return;
        if (questLogSide?.Native is QuestWindow win)
        {
            int row = win.RowOf(id);
            if (row < 0) { GD.PushWarning($"quest {id} is not in the list"); return; }
            if (row < win.List.First || row >= win.List.First + QuestWindow.ShownRows) win.List.MoveTo(row);
            var (px, py) = QuestPoint(questLog, QuestWindow.ListX + QuestWindow.RowWidth / 2, QuestWindow.ListY + (row - win.List.First + 0.5) * QuestWindow.RowHeight);
            questLog.Player.Click(px, py);
            questLog.Step(10);
            return;
        }
        if (questLogSide?.Native is QuestWindowState journal)
        {
            if (journal.RowOf(id) is >= 0 and var row) journal.PickRow(row); else GD.PushWarning($"quest {id} is not in the list");
            return;
        }
        var h = questLog.Host;
        int index = Ms2.Avm2.Rt.ToInt32(h.Invoke("getIndex", (uint)id));
        var list = h.Child("m_questList");
        if (index < 0 || list == null) { GD.PushWarning($"quest {id} is not in the list"); return; }
        int scroll = Ms2.Avm2.Rt.ToInt32(h.Get(list, "scrollPosition"));
        if (h.Invoke(list, "getRendererAt", index - scroll) is not Ms2.Avm2.Flash.AsDisplayObject r) { GD.PushWarning("no renderer for row " + index); return; }
        var b = r.GetBounds(null);
        questLog.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        questLog.Step(10);
    }

    QuestTable questTable;                  // the quest log's tables, taken when the log first lists (QuestDataTable, CQuestUIData)

    /// <summary>
    /// The session's quest tables (<see cref="questTable"/>), read once for every dialog that asks (the quest log, the
    /// achievements, mail, fame, mastery, the fishing book, the side popups): the ones the npc dialogs read
    /// (<see cref="TextTables.Quests"/>), from the per-install cache, so the first of them to open does not parse the quest XML.
    /// The scene keeps the ones it took: a language change shows from the next scene, and this one is whole until it goes.
    /// </summary>
    QuestTable SessionQuestTable() => questTable ??= TextTables.Quests.Get(assets.Packs, assets.Language);
    static Dictionary<int, (int Continent, int Region)> fieldCodes;

    /// <summary>
    /// The quest log's data: the quest tables and the character's quest state. The state comes from the server (the quest
    /// packets) of a live session (<see cref="Ms2Godot.Net.LiveQuestState"/>); offline the character has no quest records
    /// and can accept nothing (<see cref="NoQuestState"/>), so every list is empty. A shot with --questlog-fixture lists made-up state.
    /// </summary>
    QuestLog QuestLogSource()
    {
        try
        {
            var perf = PerfLog.On && questTable == null ? new PerfLog.Steps("quest tables") : null;
            fieldMeta ??= QuestMapGraph.SharedMeta(assets.Packs);
            perf?.Step("field-meta");
            SessionQuestTable();
            perf?.Step("quest-table");
            perf?.Done();
            fieldCodes ??= QuestTable.FieldCodes(assets.Packs, FieldData.Document(assets.Packs));   // the session's parsed table
            var live = Ms2Godot.Net.LiveSession.Instance;
            IQuestState state = questFixture ? new QuestShotState(questTable, data.Player.Level)
                : live?.GameSession != null
                    ? live.QuestStartState(assets.Packs, questTable)   // kept by the quest tracker across level-ups and job changes: asked again at each use
                    : new NoQuestState(data.Player.Level);
            return new QuestLog(questTable, state) { Meta = fieldMeta, FieldCodes = fieldCodes, CurrentField = () => xblockFieldId };
        }
        catch (Exception e) { GD.PushWarning("quest log: " + e.Message); return null; }
    }

    Ms2Godot.Net.LiveQuestState MakeItemQuestState(Ms2Godot.Net.LiveSession live) =>
        live.QuestStartState(assets.Packs, questTable);

    /// <summary>
    /// CQuestManager::GetQuestItemLinks (questmanager_2.cpp:1304) for an item tooltip: the quests of the item in the quest
    /// tables, checked against the live session's quest records and job (<see cref="Ms2.Ui.Items.ItemTooltip.QuestItemLinks"/>);
    /// the tables also name the quests (<see cref="UiModel.Quests"/>). Offline the character has no quest state, so no links.
    /// </summary>
    IReadOnlyList<Ms2.Ui.Items.QuestItemLink> ItemQuestLinks(Ms2.Ui.Items.Item item)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.GameSession == null || questTable == null && QuestLogSource() == null) return null;
        if (questTable != null && questTable.QuestIdsByKey((uint)item.ItemId, 0).Count == 0 && questTable.QuestIdsByKey((uint)item.ItemId, 1).Count == 0)
            return null;       // no quest names the item: nothing to link, so no state object per call
        hudModel.Quests = questTable;
        return Ms2.Ui.Items.ItemTooltip.QuestItemLinks(questTable, MakeItemQuestState(live), item);
    }

    static bool HasRunningTermTag(string name) =>
        Ms2.Net.Packets.TermTagStore.Instance.Loaded && Ms2.Net.Packets.TermTagStore.Instance.Running(name) != null;
    static int? LiveQuestStateCode(int id) =>
        Ms2Godot.Net.LiveSession.Instance?.Quests.Get(id)?.State;
    static readonly Func<int, int?> LiveQuestStateReader = LiveQuestStateCode;
    static readonly Func<string, bool> RunningTermTagReader = HasRunningTermTag;

    /// <summary>
    /// CQuestManager::FUN_1416ce6a0 (@0x1416ce6a0, questmanager_2.cpp:1280) for an item slot's quest mark
    /// (ASSlot::SetItemQuestMark, asitemslot.cpp:1175): 0 can start, 1 in progress, 2 complete, 4 none.
    /// Zero allocations for both unlinked and quest-linked items.
    /// </summary>
    int ItemQuestMark(Ms2.Ui.Items.Item item)
    {
        if (item == null) return 4;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.GameSession == null || (questTable == null && QuestLogSource() == null)) return 4;
        if (questTable.QuestIdsByKey((uint)item.ItemId, 0).Count == 0 && questTable.QuestIdsByKey((uint)item.ItemId, 1).Count == 0)
            return 4;
        hudModel.Quests = questTable;
        return Ms2.Ui.Items.ItemTooltip.QuestItemState(questTable, LiveQuestStateReader, RunningTermTagReader, live.Me.User?.JobCode, item);
    }

    List<MovieDialog> eventWidgets;     // the event widgets opened at field entry, kept across a window relayout

    Control eventWidgetRoot;            // the HUD root the event widgets open in

    /// <summary>
    /// The HUD build: the event widgets' listeners, then the field entry's open (<see cref="OpenEventWidgets"/>).
    /// </summary>
    void EventWidgets(Control ui)
    {
        eventWidgets = new List<MovieDialog>();
        eventWidgetRoot = ui;
        WatchBurning(Ms2Godot.Net.LiveSession.Instance);
        unwatchEventWidgets?.Invoke();
        unwatchEventWidgets = null;
        OpenEventWidgets();
        WatchGuideQuests();     // the guide window is a quest listener of its own (vfunc_o178_8 @0x140f84f30), widget open or not
    }

    /// <summary>
    /// UIEventWidgetDialog::FUN_140c59350 (@0x140c59350), which CUIService::FUN_141ad9e50(0x620001d) runs at every field entry
    /// (uiservice.cpp:777; the scene leave's FUN_141ada610 clears its gate, uiservice.cpp:1149): each event widget whose event is on
    /// (vfunc_84) opens, one already open stays as it is. The level-up package reads the quest tables and the character's quest
    /// state; the burning widget reads the session's held burning contexts and event values (<see cref="NewBurningWidget"/>), so an
    /// event that starts in the field shows its widget at the next field entry.
    /// </summary>
    void OpenEventWidgets()
    {
        if (eventWidgetRoot == null || !IsInstanceValid(eventWidgetRoot) || eventWidgets == null) return;
        var log = QuestLogSource();
        var widgets = new List<Ms2.Ui.Hud.EventWidgetController>();
        if (log != null && !EventWidgetOpen<Ms2.Ui.Hud.LevelUpPackageWidgetController>())
            widgets.Add(new Ms2.Ui.Hud.LevelUpPackageWidgetController(hudModel) { Table = questTable, State = log.State });
        if (!EventWidgetOpen<Ms2.Ui.Hud.BurningEventWidgetController>()) widgets.Add(NewBurningWidget(Ms2Godot.Net.LiveSession.Instance));
        var ui = eventWidgetRoot;
        foreach (var c in Ms2.Ui.Hud.EventWidgetSet.ToOpen(widgets, t => eventWidgets.Exists(m => m.Host.Controller.GetType() == t)))
        {
            var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
            c.Unloaded += () =>
            {
                eventWidgets.Remove(m); m.Host.Unload(); m.QueueFree();
                if (burningWidget == c) burningWidget = null;
            };
            if (c is Ms2.Ui.Hud.BurningEventWidgetController burning) burningWidget = burning;   // the EventReward 0x0f reply updates the open one
            c.OpenUi += () => { if (c is Ms2.Ui.Hud.LevelUpPackageWidgetController && levelUpGuide is not { IsClosed: false }) OpenLevelUpGuide(); };   // vfunc_87: OpenDialog(0x4efa)
            if (c is Ms2.Ui.Hud.LevelUpPackageWidgetController package) package.SendGuideReward += SendGuideReward;
            eventWidgets.Add(m);
            ui.AddChild(m);
        }
    }

    bool EventWidgetOpen<T>() where T : Ms2.Ui.Hud.EventWidgetController => eventWidgets.Exists(m => m.Host.Controller is T);

    Action unwatchEventWidgets;

    /// <summary>The open item slot windows' quest listeners (InvenSlot, PetSlot and StoreSlot vfunc_o178_1/2/5): their slots refresh.</summary>
    void RefreshQuestSlots()
    {
        if (InventoryOpen) inventory.OnQuestChanged();
        if (PetSystemOpen) petSystem.OnQuestChanged();
        if (StoreOpen) store.OnQuestChanged();
    }

    /// <summary>
    /// A quest update of the level guide quest the open panels show: the level-up package widget and the level-up guide
    /// window both read it (vfunc_o178_8 @0x140c59740 and @0x140f84f30), so the claim's reply (the quest rewarded) moves both.
    /// Each is its own quest listener in the client, so the guide window gets updates also when no widget opened.
    /// </summary>
    void WatchGuideQuests()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action<int> onQuest = id =>
        {
            if (id == 0)
            {
                // Bulk quest list load/reload (OnQuest mode 0x16): refresh all quest-driven menu badges
                gameMenu?.UpdateNotifyCount(0x4efa);
                gameMenu?.UpdateNotifyCount(0x4f53);
                gameMenu?.UpdateNotifyCount(0x4f18);
                gameMenu?.OnType5QuestChanged();
                gameMenu?.OnType7QuestChanged();
                RefreshQuestSlots();
                return;
            }
            // by index from the end: an update with no quest left closes the widget, whose unload takes it out of the list
            for (int i = eventWidgets.Count - 1; i >= 0; i--)
                if (i < eventWidgets.Count && eventWidgets[i].Host.Controller is Ms2.Ui.Hud.LevelUpPackageWidgetController w) w.OnQuestUpdated(id);
            levelUpGuide?.OnQuestUpdated(id);
            levelUpPackage?.OnQuestUpdated(id);
            int qtype = questTable?.Quest(id)?.Type ?? -1;
            if (qtype == 3)
            {
                var rec3 = QuestLogSource()?.State.Get(id);
                if (rec3 != null) gameMenu?.OnType3QuestChanged(rec3.Complete, rec3.IsRewarded);   // vfunc_o178_8 (uigamemenudialog.cpp:979-987)
                else gameMenu?.OnType3QuestChanged(complete: false, rewarded: true);                 // removed/abandoned type-3 quest: recount 0x4efa & 0x4f53
            }
            else if (qtype == 5)
                gameMenu?.OnType5QuestChanged();                                 // vfunc_o178_10 (uigamemenudialog.cpp:1013-1021)
            else if (qtype == 7)
                gameMenu?.OnType7QuestChanged();                                 // vfunc_o178_11 (uigamemenudialog.cpp:1024-1027)
            else
                gameMenu?.UpdateNotifyCount(0x4f2f);       // the package quests' complete count
            if (DailyMissionOpen) dailyMission.OnQuestUpdated(id);     // vfunc_o178_8 @0x140bffd70, a listener while open
            if (WeddingOpen) weddingSide.OnQuestUpdated(id);      // the mission page's vfunc_o178_12 @0x140fe8e20, a listener while open
        };
        // the item slot windows' quest listener slots: start, complete and remove (see QuestSlotListener)
        live.Quests.Changed += onQuest;
        var detachSlots = Ms2.Ui.Hud.QuestSlotListener.Attach(live.Quests, id => questTable?.Quest(id)?.Type ?? -1, RefreshQuestSlots);
        var unwatchPackage = WatchLevelUpPackage(live);
        unwatchEventWidgets = () => { live.Quests.Changed -= onQuest; detachSlots(); unwatchPackage(); };
    }

    /// <summary>Quest 0x18 with a level guide quest, the one request the level-up guide window's claim and the level-up
    /// package widget's click both send (UILevelUpGuideDialog @0x140f85290, UILevelUpPackageWidgetDialog @0x140c59b30).</summary>
    void SendGuideReward(int quest)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.SendTalk(new Ms2.Net.Packets.QuestGuideRewardRequest(quest));
        else GD.Print($"level-up guide: reward of quest {quest} not sent (offline)");
    }

    FieldMissions fieldMissions;            // the quest and description tables (TextTables.Missions)
    static FieldMeta fieldMeta;


    // ---- world map: uiworldmapdialog run by its own ActionScript, UIWorldMapDialog's C++ side as WorldMapController -----

    MovieDialog worldMap;
    Ms2.Ui.WorldMap.WorldMapQuests worldMapQuests;      // the quest lines; its npc field table is read once, the character's state each open
    Ms2.Ui.Hud.WorldMapController worldMapSide;     // kept between opens, as the client keeps the dialog (the island indices)
    readonly Ms2.Ui.WorldMap.WorldMapFieldTrail worldMapTrail = new();     // SelectFieldTile at each field entry
    Ms2.Ui.WorldMap.WorldMapTable worldMapTable;    // WorldMapManager (WindowTables.WorldMap: one per string language)
    static Ms2.Ui.WorldMap.FieldMissionTable fieldMissionTable;    // CFieldMissionTable, read once
    UiAssets.ImageReadAhead worldMapTileReads;    // the open's tile files read on a worker (WorldMapController.TilesQueued)

    bool WorldMapOpen => worldMap != null && worldMapSide?.IsClosed == false;
    Action unwatchWorldMap;

    /// <summary>The Worldmap packet goes to the dialog while it is open (UIWorldMapDialog::vfunc_79).</summary>
    /// <summary>MoveEventField: the open world map's refusal notice (vfunc_79 returns while it is closed).</summary>
    void MoveEventFieldPacket(byte mode)
    {
        if (!WorldMapOpen) return;
        worldMapSide.OnMoveEventField(mode);
    }

    void WorldmapPacket(Ms2.Net.Packets.Worldmap w)
    {
        if (!WorldMapOpen) return;
        worldMapSide.OnWorldmap(w);
        if (Ms2Godot.Net.LiveSession.LiveCheck && w.Mode == 0)
            GD.Print("live: world map boss icons " + string.Join(", ", worldMapSide.BossIcons.Select(b =>
                $"npc {b.Npc} field {b.Field} type {b.Type} channels [{string.Join(' ', b.Channels)}]")));
    }

    /// <summary>CUIService::ToggleDialog(0x4e42): M (action 400006), the game menu's entry and the minimap's button.</summary>
    /// <summary>TaxiStationAction::vfunc_2 (@0x14095bef0, actionkeyobject.cpp:811-821): the world map (0x4e42) opens when
    /// closed, SetTaxiMode(1), then guide trigger 0x11.</summary>
    void TaxiKey()
    {
        if (!WorldMapOpen) OpenWorldMap();
        if (WorldMapOpen) worldMapSide.SetTaxiMode(1);   // Unk_GetUI(0x4e42); a map that did not open holds no keys
        Ms2.Ui.Guide.GuideManager.Current?.AddTrigger(Ms2.Ui.Guide.GuideTrigger.TaxiAction, 0, 0);
    }

    /// <summary>The world map's TakeTaxi hooks over the live session (offline: no player, so no taxi runs).</summary>
    void WireTaxi(Ms2.Ui.Hud.WorldMapController c)
    {
        c.HasPlayer = () => Ms2Godot.Net.LiveSession.Instance is { TaxiPlayerReady: true };
        c.PlayerDead = () => Ms2Godot.Net.LiveSession.Instance?.TaxiPlayerDead ?? false;
        c.PlayerInCubeMode = () => Ms2Godot.Net.LiveSession.Instance?.CubeCraft.InCubeMode == true;   // MyPC::IsInCubeMode (CheckCashTaxi)
        c.PlayerStateId = () => Ms2Godot.Net.LiveSession.Instance?.TaxiPlayerStateId ?? 0;
        c.CanEnterState = next => Ms2Godot.Net.LiveSession.Instance is { } l && Ms2.Ui.OwnPcState.CanEnterCall(next, l.OwnCurStateIdNow, l.OwnCurSubStateNow);   // FUN_141527160 (mypc.cpp:1873-1882), the sub FUN_14166cc80
        c.PlayerRotation = () => Ms2Godot.Net.LiveSession.Instance?.TaxiPlayerRotation ?? default;
        c.StationRotations = () => (System.Collections.Generic.IReadOnlyList<Vec3>)Ms2Godot.Net.LiveSession.Instance?.TaxiAction.StationRotations ?? System.Array.Empty<Vec3>();
        c.TurnForTaxiCall = r => Ms2Godot.Net.LiveSession.Instance?.TurnForTaxiCall(r);
        c.StationNear = () => Ms2Godot.Net.LiveSession.Instance?.TaxiStationNear ?? false;
        c.Mesos = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0;   // DAT_143ab2898
        c.Merats = () => hudModel.HasLocalPlayer ? Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) : 0;   // GetMeratBalance
        c.PlayerRiding = () => Ms2Godot.Net.LiveSession.Instance?.TaxiPlayerRiding ?? false;
        c.RideeData = () => Ms2Godot.Net.LiveSession.Instance?.OwnRideeData ?? (false, 0, false);
        c.SendPacket = p =>
        {
            if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
            sinks.Own(v => live.TaxiAfterRideOff = v, () => live.TaxiAfterRideOff, (Action<Ms2.Net.Packets.RideOffAction>)(a => c.AfterRideOff(a)));      // the answer's ride off starts the call (mypc.cpp:3414-3419)
            live.SendRideOffRequest(p);
        };
        c.SystemNotice = id => Ms2Godot.Net.LiveSession.Instance?.SystemNoticeSink?.Invoke(Ms2.Ui.Hud.MessageBoxData.Common(id));
        // MoveByPortal: PCBase::vfunc_65 and RequestMoveEventField
        c.PlayerInBattle = () => Ms2Godot.Net.LiveSession.Instance?.SelfInBattle ?? false;
        c.SendMoveEventField = p => Ms2Godot.Net.LiveSession.Instance?.SendTalk(p);
        c.StartTaxiCall = field =>
        {
            if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
            var k = Ms2.Ui.FeatureElements.Constants(assets.Packs);
            live.TaxiCallDurationMs = k.Int("TaxiCallDuration", 3000);
            live.TaxiBestDriverDurationMs = k.Int("TaxiCallBestDriverDuration", 3000);
            live.TaxiBestDriverLevel = k.Int("TaxiCallBestDriverLevel", 25);
            live.StartTaxiCall(field, PlayerLevel);
        };
        // the air taxi (CheckCashTaxi, FUN_141b614c0, TakeCashTaxi): the live session's bag, VIP time and cash call
        var constants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        c.PlayerVip = () => Ms2Godot.Net.LiveSession.Instance is { } l && l.Me.PremiumTime > l.ServerTime;   // PC::IsVip
        c.FeatureEnabled = id => hudModel.IsFeatureEnabled(id);
        c.FreeAirTaxi = () => Ms2Godot.Net.LiveSession.Instance?.EventStates.FreeAirTaxiActive ?? false;   // CGameRule::IsFreeAirTaxiActive
        c.TicketCount = tag => Ms2Godot.Net.LiveSession.Instance?.TicketCount(tag) ?? 0;
        c.AirTaxiDiscountRate = () => Ms2Godot.Net.LiveSession.Instance?.OwnAbilityRate(0xaa) ?? 0f;     // GetAbilityRate(0xaa)
        c.MeratAirTaxiPrice = () => constants.Int("MeratAirTaxiPrice", (int)Ms2.Ui.CashCall.DefaultMeratAirTaxiPrice);
        var warp = new HashSet<int>();      // Values<int> WarpOpenContinent: WarpOpenContinent0, 1, ... until one is missing
        for (int i = 0; constants.String("WarpOpenContinent" + i) != null; i++) warp.Add(constants.Int("WarpOpenContinent" + i, 0));
        c.WarpOpenContinents = warp;
        HashSet<int> shadow = null;
        c.IsShadowContinent = code =>
        {
            try { shadow ??= Ms2.Ui.PortalAction.ShadowContinents(assets.Packs); } catch { shadow = new HashSet<int>(); }
            return shadow.Contains(code);
        };
        c.StartCashCall = field =>
        {
            if (Ms2Godot.Net.LiveSession.Instance is { } live)
            {
                // the session outlives a HUD scene (character select, then enter again): each scene points the call's reads at its own
                // model, and its exit takes them back
                live.CashCallFeature = id => hudModel.IsFeatureEnabled(id);
                live.CashCallMerats = () => hudModel.HasLocalPlayer ? Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) : 0;
            }
            Ms2Godot.Net.LiveSession.Instance?.StartCashCall(field);
        };
    }

    /// <summary>WorldService::FUN_141bd7bf0 / FUN_141bd7c60 (worldservice_1.cpp:8161-8194) over the fields loaded since the last
    /// call: each one's parent field, then the field, joins DAT_143ab3058 when its world map tile is public (m_21).</summary>
    void FoldLoadedFields()
    {
        if (worldMapTable == null) return;
        var d = StubHudData.Instance;
        Ms2.Ui.WorldMap.VisitedFieldList.Fold(d.VisitedFields, d.LoadedFields, ParentFieldOf, TileLoaded);
    }

    /// <summary>GetServerTime for the npcs' time windows; the machine's clock offline.</summary>
    static long NpcWindowTime => Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>FUN_1406fbb50 (<see cref="FieldMeta.NpcFieldOpen"/>) for the minimap, the world map, the dictionary and the level-up guide.</summary>
    bool NpcFieldOpen(int npc, int field) =>
        (fieldMeta ??= QuestMapGraph.SharedMeta(assets.Packs)).NpcFieldOpen(npc, field, NpcWindowTime, Ms2.Net.MsTime.CalcZoneOffset);

    int? ParentFieldOf(int id) => (fieldMeta ??= QuestMapGraph.SharedMeta(assets.Packs)).ParentFields.TryGetValue(id, out int p) ? p : null;

    /// <summary>FUN_141bd7c60's check: the field's world map tile is loaded (m_21, "public").</summary>
    bool TileLoaded(int id) => worldMapTable?.FindTile((uint)id) is { Public: true };

    /// <summary>The world map's DAT_143ab3058 copy (FUN_141b58f00 reads it at the open).</summary>
    IEnumerable<uint> VisitedFieldIds()
    {
        FoldLoadedFields();
        foreach (int id in StubHudData.Instance.VisitedFields) yield return (uint)id;
    }

    void ToggleWorldMap()
    {
        if (WorldMapOpen) worldMapSide.Close();
        else { minimapSide?.DismissToggledTab(); OpenWorldMap(); }
    }

    /// <summary>
    /// Opens the world map: its movie with UIWorldMapDialog's C++ side over WorldMapManager's tables (worldmap.xml and its
    /// files, fielddata, the map names). Offline there is no server: the icon request is answered with no icons and every
    /// field but this one shows sealed (the visited fields are the server's).
    /// </summary>
    void OpenWorldMap(string openValue = null, bool fieldMission = false)
    {
        if (GuideRefusesOpen("WorldMapDialog")) return;
        if (worldMap != null) { worldMap.Host.Unload(); worldMap.QueueFree(); worldMap = null; }
        PrepareWorldMapArt();                 // on a worker, while the map's data is read here
        var model = NewModel(hudModel);       // GetBossIconTooltip's BuildNpcRewardPreview reads the local player
        if (worldMapSide == null)
        {
            fieldMeta ??= QuestMapGraph.SharedMeta(assets.Packs);
            var meta = fieldMeta;
            try
            {
                worldMapTable ??= WindowTables.WorldMap(assets.Packs, assets.Language);   // built on the field's loading worker
            }
            catch (Exception e) { GD.PushWarning("world map: " + e.Message); return; }
            int fieldId = xblockFieldId;
            worldMapTrail.Entered(fieldId, worldMapTable);
            worldMapSide = new Ms2.Ui.Hud.WorldMapController
            {
                InHome = id => HomeOptionHost.FieldIsHome(assets.Packs, id),
                HomeReturnMap = () => Ms2Godot.Net.LiveSession.Instance?.HomeReturnMap ?? 0,
                Table = worldMapTable,
                Meta = meta,
                NpcFieldOpen = NpcFieldOpen,
                FieldId = fieldId,
                PlayerName = Ms2Godot.Net.LiveSession.Active ? hudModel.Player.Name : data.Player.Name,
                PlayerLevel = PlayerLevel,
                // the job group: live the user block's (WatchLivePlayer), offline the seeded player's (its sub job's group)
                JobGroupId = hudModel.Player.JobGroup,
                VisitedFields = VisitedFieldIds(),
                Npcs = World.FieldContents.Npcs(assets.Packs),
                Rooms = hudModel.Tables.DungeonRooms,
                Missions = fieldMissions,       // the quest tracker's, read when the HUD starts
                MissionRewards = fieldMissionTable ??= WindowTables.Missions(assets.Packs),
                // a zoom glide's frames between two steps scale the map's labels by their transform; one layout at the end
                ZoomHoldScale = o => worldMap?.View?.HoldScale(o),
                ZoomReleaseScale = () => worldMap?.View?.ReleaseScale(),
            };
            WireTaxi(worldMapSide);
            WireWorldMapDungeons(worldMapSide);
            // CFieldMetaTable's guaranteed spawns (LegionBattle) and GetServerTime for a boss's next spawn time
            worldMapSide.SpawnGuarantee = npc => Ms2Godot.Net.LiveSession.Instance?.SpawnGuarantees.Find(npc);
            worldMapSide.EventIcon = f => Ms2Godot.Net.LiveSession.Instance?.WorldmapEventIcons.Get(f);
            // CQuestManager IsQuestRewarded for the quest tiles (the sky fortress shows once its quest is rewarded); offline none is
            worldMapSide.QuestRewarded = Ms2.Ui.Hud.WorldMapController.QuestRewardedIn(() => Ms2Godot.Net.LiveSession.Instance?.Quests);
            worldMapSide.ServerUnixTime = () => Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // CGameOption etc displayEpicQuest / displayWorldQuestV2 / displayRepeatQuest: the quest log's settings
            worldMapSide.QuestDisplayOptions = () => (GameOptions.Etc.DisplayEpicQuest, GameOptions.Etc.DisplayWorldQuestV2, GameOptions.Etc.DisplayRepeatQuest);
            Settings.WorldMapZoomGlideChanged -= ApplyWorldMapZoomGlide;
            Settings.WorldMapZoomGlideChanged += ApplyWorldMapZoomGlide;
            MovieLayerHost.Layers.Changed -= OnWorldMapLayerChanged;
            MovieLayerHost.Layers.Changed += OnWorldMapLayerChanged;
            worldMapSide.Unloaded += () =>
            {
                if (worldMapTileReads != null) { assets.DropPrefetched(worldMapTileReads); worldMapTileReads = null; }
                worldMap?.Host.Unload(); worldMap?.QueueFree(); worldMap = null;
            };
        }
        // the controller is kept across opens: each open reads the option as it is now
        worldMapSide.ZoomGlide = Settings.WorldMapZoomGlide;
        // DAT_143ab3078, the found-taxi list the taxi tiles read (FUN_141b5ee80)
        var foundTaxis = new HashSet<uint>(data.FoundTaxis.Count);
        foreach (int field in data.FoundTaxis) foundTaxis.Add((uint)field);
        worldMapSide.FoundTaxis = foundTaxis;
        // MyPC GetHomeMapId (mypc.cpp:2125-2135, info +0x20, 0 without a home) and GetHomeAddress (mypc.cpp:2177-2187)
        if (Ms2Godot.Net.LiveSession.Instance is { } homeLive)
        {
            var home = homeLive.Home;
            worldMapSide.HomeField = home == null || home.HasNoHome ? 0 : home.Info.Field20;
            worldMapSide.HomeAddress = AddressTable.HomeAddress(home, homeLive.UgcMaps(), id => hudModel.Tables.MapName(id), ApartmentTexts);
        }
        // AddPartyMemberIcons: the party's online members, the own character and the channel they are told apart by
        worldMapSide.Party = partyBook;
        worldMapSide.Buddies = CommunityBook();
        worldMapSide.SelfCharacterId = () => Ms2Godot.Net.LiveSession.Instance?.CharacterId ?? 0;
        worldMapSide.CurrentChannel = () => Ms2Godot.Net.LiveSession.Instance?.CurrentChannel ?? 0;
        worldMapSide.OpenValue = openValue;
        if (fieldMission) worldMapSide.SetFieldMissionMode();   // read at the load below
        // RequestWorldmap and its answer (live); offline the icon request is answered at once with no icons. FUN_1414738f0:
        // the channel class table's count for groups 0-7, 0 for any other
        worldMapSide.BossTooltipCount = hudModel.Tables.WorldmapBossTooltipCount;
        unwatchWorldMap?.Invoke();
        unwatchWorldMap = null;
        if (Ms2Godot.Net.LiveSession.Instance is { } session)
        {
            worldMapSide.SendRequestWorldmap = (m, radio, w) => session.SendTalk(m == 0
                ? new Ms2.Net.Packets.RequestWorldmapIcons(radio, w) : new Ms2.Net.Packets.RequestWorldmapAdditional(w));
            worldMapSide.SendQuest = session.SendTalk;
            worldMapSide.ChannelLimit = group => (uint)group < 8 && group < session.ClassTable.Count ? session.ClassTable[group] : 0;
            Action<Ms2.Net.Packets.Worldmap> onWorldmap = WorldmapPacket;
            session.WorldmapReceived += onWorldmap;
            Action<byte> onMoveEventField = MoveEventFieldPacket;
            session.MoveEventFieldReceived += onMoveEventField;
            unwatchWorldMap = () => { session.WorldmapReceived -= onWorldmap; session.MoveEventFieldReceived -= onMoveEventField; };
        }
        else
        {
            worldMapSide.SendRequestWorldmap = null;
            worldMapSide.SendQuest = null;
            worldMapSide.ChannelLimit = _ => 0;
        }
        // AddQuestIcons: the character's quest records (live, or the shot fixture's) over the quest tables; the level the filters
        // read. GetLocalPlayer is WireTaxi's HasPlayer: offline there is no player, so no lines.
        worldMapSide.PlayerLevel = PlayerLevel;
        var questLog = QuestLogSource();
        worldMapSide.MissionState = questLog?.State;     // FUN_141b5f740's cleared field missions
        if (questLog == null) worldMapSide.Quests = null;
        else
        {
            // FUN_141b58f80: the npcs' start and complete lines, the quest rules (live state only), the npc quest masks
            if (worldMapQuests == null || worldMapQuests.Table != questLog.Table)
                worldMapQuests = new Ms2.Ui.WorldMap.WorldMapQuests
                {
                    Table = questLog.Table, Meta = fieldMeta, Map = worldMapTable, Marks = new Ms2.Quest.NpcQuestMarks(questLog.Table),
                    Masks = World.FieldContents.Masks(assets.Packs),
                };
            var state = questLog.State;
            worldMapQuests.State = state;
            worldMapQuests.Rules = state is Ms2.Quest.IQuestContext ctx ? new Ms2.Quest.QuestRules(questLog.Table, ctx) : null;
            worldMapQuests.MaskStatus = id => state.Get(id) is not { } r ? Ms2.Formats.World.QuestMaskTable.QuestStatus.Absent
                : r.State == 2 ? Ms2.Formats.World.QuestMaskTable.QuestStatus.Rewarded
                : r.State != 1 ? Ms2.Formats.World.QuestMaskTable.QuestStatus.Absent
                : r.Complete ? Ms2.Formats.World.QuestMaskTable.QuestStatus.Completed : Ms2.Formats.World.QuestMaskTable.QuestStatus.Active;
            worldMapSide.Quests = worldMapQuests;
        }
        // CQuestManager m_group and CountCompletedQuests80, read by UpdateFieldMission at the load, plus mission-attack hooks
        if (Ms2Godot.Net.LiveSession.Instance is { } live)
        {
            worldMapSide.MissionGroup = live.Quests.Group;
            worldMapSide.CompletedMissions = live.Quests.CompletedFieldMissions();
            var qtable = questLog?.Table;
            var attackConstants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
            worldMapSide.IsMissionAttackField = fid => qtable != null && qtable.MissionAttackAlliance((int)fid, id => live.Quests.Get((int)id)?.State == 1) != 0;
            worldMapSide.MissionAttackAlliance = fid => qtable?.MissionAttackAlliance((int)fid, id => live.Quests.Get((int)id)?.State == 1) ?? 0;
            worldMapSide.RemainingMissionAttackCount = () => attackConstants.Int("FameContentsMissionAttackCount", 5) - live.Quests.RefreshCount;
            worldMapSide.SendMissionAttack = fid =>
            {
                int reqQuest = FameTextsNow().Table.GetSeasonRequireQuest(1);
                bool reqDone = reqQuest == 0 || live.Quests.Get(reqQuest)?.State == 2;
                string reqName = qtable?.QuestName(reqQuest) ?? "";
                var qi = QuestInputs();
                bool canLeave = qi.Flag1439f4a7c && qi.ServiceType == 0 && qi.LocalPlayerAlive && qi.HasFieldData;   // FUN_1409312f0
                bool hasMission = qtable != null && qtable.MissionAttackAlliance((int)fid, id => live.Quests.Get((int)id)?.State == 1) != 0;
                WorldMapController.TrySendMissionAttack((int)fid, live.FieldId ?? 0, live.ContentShutdown.IsShutdown(0x53), reqDone, reqName,
                    canLeave, hasMission, live.Quests.RefreshCount, attackConstants.Int("FameContentsMissionAttackCount", 5),
                    hudModel.Tables.Common, hudModel.Tables.Common,
                    text => { if (!string.IsNullOrEmpty(text)) SystemNoticeText(text); },
                    live.Quests.IncrementRefreshCount, live.SendTalk);
            };
        }
        else
        {
            worldMapSide.IsMissionAttackField = _ => false;
            worldMapSide.MissionAttackAlliance = null;
            worldMapSide.RemainingMissionAttackCount = () => 0;
            worldMapSide.SendMissionAttack = null;
        }
        worldMap = OpenWorldMapMovie(worldMapSide, model);
        uiRoot.AddChild(worldMap);
    }


    // ---- level-up guide: uilevelupguidedialog run by its own ActionScript, UILevelUpGuideDialog's C++ side as LevelUpGuideController

    MovieDialog levelUpGuideMovie;
    Ms2.Ui.Hud.LevelUpGuideController levelUpGuide;     // kept between opens, as the client keeps the dialog (check boxes, slot names)
    static SortedDictionary<int, Ms2.Ui.Hud.LevelUpGuideController.Contents> recommendContents;   // LoadRecommendContents, read once

    /// <summary>CUIService::ToggleDialog(0x4efa): the game menu's level-up guide.</summary>
    void ToggleLevelUpGuide()
    {
        if (levelUpGuideMovie != null && levelUpGuide?.IsClosed == false) levelUpGuide.Close();
        else OpenLevelUpGuide();
    }

    /// <summary>
    /// Opens the level-up guide over the quest log's tables and quest state (offline: no records, so every guide is locked
    /// and no event guide shows) and table/recommendContents.xml. A reward claim sends Quest 0x18 on a live session; the
    /// world map link opens the world map at the row's field or search text; the dungeon room dialog and the other
    /// linked dialogs but the inventory are not in this HUD yet and are only logged.
    /// </summary>
    void OpenLevelUpGuide()
    {
        if (GuideRefusesOpen("LevelUpGuideDialog")) return;
        if (levelUpGuideMovie != null) { levelUpGuideMovie.Host.Unload(); levelUpGuideMovie.QueueFree(); levelUpGuideMovie = null; }
        var log = QuestLogSource();
        if (log == null) return;
        if (levelUpGuide == null)
        {
            recommendContents ??= Ms2.Ui.Hud.LevelUpGuideController.LoadContents(assets.Table("table/recommendcontents.xml"),
                e => Ms2.Ui.FeatureElements.IsAvailable(assets.Packs, e));
            levelUpGuide = new Ms2.Ui.Hud.LevelUpGuideController
            {
                Rows = recommendContents,
                Npcs = World.FieldContents.Npcs(assets.Packs),
                Meta = fieldMeta,
                NpcFieldOpen = NpcFieldOpen,
            };
            levelUpGuide.SendGuideReward += SendGuideReward;
            levelUpGuide.OpenWorldMap += (field, search) =>
            {
                if (!WorldMapOpen) OpenWorldMap();
                if (field != 0) worldMapSide?.SetPendingField(field);
                if (search.Length != 0) worldMapSide?.SetPendingSearch(search);
            };
            levelUpGuide.OpenDungeonRoom += OpenDungeonRoomOf;
            levelUpGuide.OpenDialog += name =>
            {
                if (name == "InventoryDialog") { if (inventory == null || inventory.IsClosed) ToggleInventory(); }
                else GD.Print($"level-up guide: {name} is not in this HUD yet");
            };
            levelUpGuide.Unloaded += () =>
            {
                levelUpGuideMovie?.Host.Unload();
                levelUpGuideMovie?.QueueFree();
                levelUpGuideMovie = null;
                gameMenu?.OnDialogClosed(0x4efa);
            };
        }
        levelUpGuide.Table = questTable;
        levelUpGuide.State = log.State;
        levelUpGuideMovie = new MovieDialog(assets, levelUpGuide, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(levelUpGuideMovie);
        gameMenu?.OnDialogOpened(0x4efa);
    }


    /// <summary>CFeatureManager by id for the bold words' dictionary links (feature 0x2f) and the dictionary's tables.</summary>
    void SetWordFeatures() =>
        questTable.Words.FeatureEnabled = id => id >= 1 && id <= Ms2.Ui.FeatureTable.Names.Length
                                                && Ms2.Ui.LobbyFeatures.IsEnabledByName(assets.Packs, Ms2.Ui.FeatureTable.Names[id - 1]);


    // ---- dictionary: uigamedictionarydialog run by its own ActionScript, UIGameDictionaryDialog's C++ side as GameDictionaryController

    MovieDialog gameDictionaryMovie;
    Ms2.Ui.Hud.GameDictionaryController gameDictionary;  // kept between opens, as the client keeps the dialog (tab, search text)

    /// <summary>CUIService::ToggleDialog(0x4f0b): the game menu's dictionary.</summary>
    void ToggleGameDictionary()
    {
        if (gameDictionaryMovie != null && gameDictionary?.IsClosed == false) gameDictionary.Close();
        else OpenGameDictionary();
    }

    /// <summary>
    /// Opens the dictionary over the reserved word table's dictionary lists, the npc table and the field meta. Offline no
    /// npc field has an open time window (no server time), and the item tooltip's owner is the fixture character.
    /// </summary>
    void OpenGameDictionary(int tab = -1, string search = null)
    {
        if (GuideRefusesOpen("GameDictionaryDialog")) return;
        if (gameDictionaryMovie != null) { gameDictionaryMovie.Host.Unload(); gameDictionaryMovie.QueueFree(); gameDictionaryMovie = null; }
        if (QuestLogSource() == null) return;
        SetWordFeatures();
        if (gameDictionary == null)
        {
            gameDictionary = new Ms2.Ui.Hud.GameDictionaryController
            {
                Words = questTable.Words,
                Npcs = World.FieldContents.Npcs(assets.Packs),
                Meta = fieldMeta,
                NpcFieldOpen = NpcFieldOpen,
                SpawnGuarantee = npc => Ms2Godot.Net.LiveSession.Instance?.SpawnGuarantees.Find(npc),   // LegionBattle's rows
            };
            gameDictionary.Owner = () =>
            {
                var live = Ms2Godot.Net.LiveSession.Instance;
                var me = live != null ? live.Me : OfflineMe();
                return me?.ToPcInfo(live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()) is { } r ? (r.CharacterId, r.Name) : null;
            };
            gameDictionary.Unloaded += () =>
            {
                gameDictionaryMovie?.Host.Unload();
                gameDictionaryMovie?.QueueFree();
                gameDictionaryMovie = null;
            };
        }
        // the link's tab and search reach the load through OpenTabWithSearch (its fields, read by OnLoadComplete)
        if (tab >= 0) gameDictionary.OpenTabWithSearch(tab, search ?? "", true);
        gameDictionaryMovie = new MovieDialog(assets, gameDictionary, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(gameDictionaryMovie);
    }


    // ---- learning quest: uilearningquestdialog run by its own ActionScript, UILearningQuestDialog's C++ side as LearningQuestController

    MovieDialog learningQuestMovie;
    MovieVideo learningQuestVideo;
    Ms2.Ui.Hud.LearningQuestController learningQuest;
    Action unwatchLearningQuest;
    static SortedDictionary<int, Ms2.Ui.Hud.LearningQuestController.Learning> learningRows;   // CLearningQuestTable, read once
    static Dictionary<int, int> learningNewMarks;    // the dialog's m_310 of this game session, kept across field scenes
    static long learningNewMarksFor = -1;            // the character it was made for
    bool learningAutoOpenOff;                        // the live harness's switch: no opening by itself

    /// <summary>
    /// The dialog object, made at field entry (the client builds it with the UI and keeps it): the seen files read, and for
    /// the first field of a character the game start's new marks (NotifyGameStart) and OnChangeServer's
    /// <see cref="Ms2.Ui.Hud.LearningQuestController.MarkDirty"/>. A completed quest (vfunc_o178_2) and a level change
    /// (vfunc_oa0_9) mark it again; <see cref="_Process"/> runs its vfunc_72, which opens it on a new learning quest.
    /// </summary>
    void LearningQuest()
    {
        if (learningQuest != null) return;       // a window relayout keeps it
        var log = QuestLogSource();
        if (log == null) return;
        try
        {
            learningRows ??= Ms2.Ui.Hud.LearningQuestController.Load(
                Ms2.Ui.FeatureElements.Collect(assets.Packs, assets.Table("table/learningquest.xml").Root, "learning", "id"), questTable);
        }
        catch (Exception e) { GD.PushWarning("learning quest table: " + e.Message); return; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var folders = GameOptions.Folders();
        long who = Ms2Godot.Flow.Session.Chosen?.User?.CharacterId ?? 0;
        bool gameStart = learningNewMarks == null || learningNewMarksFor != who;
        if (gameStart) { learningNewMarks = new Dictionary<int, int>(); learningNewMarksFor = who; }
        var c = learningQuest = new Ms2.Ui.Hud.LearningQuestController
        {
            Rows = learningRows,
            Table = questTable,
            State = log.State,
            NewMarks = learningNewMarks,
            HasLocalPlayer = () => true,
            PlayerLevel = () => hudModel.Player.Level,
            FieldId = () => live?.FieldId ?? xblockFieldId,
            // GetSubSceneId() == 0x620001d, as the EP gauge reads it (PlayerEpGauge.cs)
            InFieldScene = () => MovieLayerHost.Layers.InFieldSubScene && Ms2Godot.Net.LiveSession.Instance?.Cinematic.KeyMode != true,
            // DAT_143ab2878 / DAT_143ab287c, the last RequestFieldEnter (the quest buttons read them the same way)
            FieldEntry = () => Ms2Godot.Net.LiveSession.Instance?.CurrentEntry is { } e ? (e.FieldType, e.InstanceType) : (0, 0),
            AutoOpenOff = () => GameOptions.LearningQuest.Value || learningAutoOpenOff,
            // MyPC::HasNoHome (mypc.cpp:2075, uilearningquestdialog.cpp:172): true offline or without a home
            HasNoHome = () => live == null || live.Home.HasNoHome,
            CharacterFile = folders == null ? null : System.IO.Path.Combine(folders.Value.Character, "learningQuestCharacter.xml"),
            AccountFile = folders == null ? null : System.IO.Path.Combine(folders.Value.Account, "learningQuestAccount.xml"),
        };
        c.SendStart += id =>
        {
            if (live != null) live.SendTalk(new Ms2.Net.Packets.QuestLearningRequest(id));
            else GD.Print($"learning quest: start of learning quest {id} not sent (offline)");
        };
        c.OpenModelHouse += () => { if (!ModelHouseOpen) OpenModelHouse(0); };
        c.OpenRequested += OpenLearningQuestMovie;
        c.Unloaded += () =>
        {
            learningQuestMovie?.Host.Unload();
            learningQuestMovie?.QueueFree();
            learningQuestMovie = null;
            learningQuestVideo = null;
            gameMenu?.OnDialogClosed(0x4f18);
        };
        c.LoadSeen();
        if (gameStart) { c.OnGameStart(); c.MarkDirty(); }
        gameMenu?.UpdateNotifyCount(0x4f18);   // if GameMenu opened synchronously before LearningQuest(), refresh 0x4f18 now
        Action<Ms2.Ui.StatusEvent> onStatus = e => { if (e == Ms2.Ui.StatusEvent.Level) c.MarkDirty(); };
        hudModel.Changed += onStatus;
        var unlistenQuests = live == null ? null : c.ListenToQuests(live.Quests, id => questTable?.Quest(id)?.Type ?? -1);
        Action onChangeMyPc = c.OnChangeMyPc;   // NotifyChangeMyPC (FUN_140ea1d70): the seen marks dropped
        Ms2.Ui.NotifyChangeMyPc.Posted += onChangeMyPc;
        unwatchLearningQuest = () =>
        {
            hudModel.Changed -= onStatus;
            unlistenQuests?.Invoke();
            Ms2.Ui.NotifyChangeMyPc.Posted -= onChangeMyPc;
        };
    }

    /// <summary>FUN_141924680, the dialog shown: its movie with the guide video's picture (setVideo's VideoPlayer in m_video).</summary>
    void OpenLearningQuestMovie()
    {
        if (learningQuestMovie != null) { learningQuestMovie.Host.Unload(); learningQuestMovie.QueueFree(); learningQuestMovie = null; }
        var m = learningQuestMovie = new MovieDialog(assets, learningQuest, hudModel, ScreenMode.PixelSize(GetWindow()));
        learningQuestVideo = new MovieVideo(m, assets.Packs, () =>
            m.Host.Child("m_video") is Ms2.Avm2.Flash.AsContainer video ? video.getChildByName("videoPlayer") : null);
        m.AddChild(learningQuestVideo);
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4f18);
    }

    /// <summary>
    /// UIGameMenuDialog::OpenLearningQuestDialog (@0x14193bdf0), the game menu's learning quest entry: nothing while the
    /// dialog is open; on a field that does not allow it the notice s_learning_quest_dungeon, else the first learning quest
    /// that can be taken opens it, or the notice s_learning_quest_empty when there is none. It does not close the dialog.
    /// </summary>
    void OpenLearningQuest()
    {
        if (learningQuest == null || !learningQuest.IsClosed) return;
        if (!learningQuest.FieldAllows()) SystemNotice("s_learning_quest_dungeon");
        else if (!learningQuest.PickFirst(false)) SystemNotice("s_learning_quest_empty");
    }


    // ---- lapenshard window: uilapenshardsystemdialog, UILapenshardSystemDialog's C++ side as LapenshardSystemController

    MovieDialog lapenshardMovie;
    Ms2.Ui.Hud.LapenshardSystemController lapenshard;
    /// <summary>Drops the open window's session handlers (its packets and the item events listener, vfunc_67 FUN_1419caeb0); run by
    /// its close, a reopen and the HUD's leave (<see cref="UnwatchSessionLeftovers"/>), where the movie goes without its Unloaded.</summary>
    Action unwatchLapenshard;

    /// <summary>CUIService::ToggleDialog(0x4f6d): the skill book's lapenshard button and the game menu entry.</summary>
    void ToggleLapenshard()
    {
        if (lapenshardMovie != null && lapenshard?.IsClosed == false) lapenshard.Close();
        else OpenLapenshard();
    }

    /// <summary>The inventory's items of a tab as the bag's copies, by inventory slot.</summary>
    List<Ms2.Ui.Items.Item> LapenshardBagItems(Ms2Godot.Net.LiveSession live, int cat)
    {
        var rows = new List<Ms2.Net.Packets.EquipItem>();
        foreach (var e in live.Items.All) if (live.Items.TabOf?.Invoke(e.Id) == cat) rows.Add(e);   // perf-ok: once per bag build, not per frame
        rows.Sort((x, y) => x.InventorySlot.CompareTo(y.InventorySlot));
        var items = new List<Ms2.Ui.Items.Item>();
        foreach (var e in rows)
            if (Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) is { } item) items.Add(item);
        return items;
    }

    /// <summary>--uigen-open lapenshard: the window offline with one lapenshard worn per colour and the rest in the bag (no session).</summary>
    void OpenLapenshardShot()
    {
        var t = hudModel.Tables;
        hudModel.Player.Level = 99; hudModel.Player.JobGroup = 10;
        var usable = new List<int>();
        foreach (int i in t.Lapenshards.ItemIds())
            if (t.Items.Get(i) is { IsLapenshard: true } d && d.IsJobAllowed(10) && d.IsLevelAllowed(99) && t.Lapenshards.Mask(i) is 1 or 2 or 4) usable.Add(i);
        usable.Sort();
        var worn = new List<(int, int)>();
        foreach (var (slot, mask) in new[] { (1, 1u), (3, 2u), (5, 4u) })
            foreach (int i in usable)
                if (t.Lapenshards.Mask(i) == mask) { worn.Add((slot, i)); break; }
        hudModel.Player.Lapenshards.Apply(new Ms2.Net.Packets.LapenshardMessage.Worn(worn.ToArray()));   // perf-ok: shot hook, runs once
        OpenLapenshard(offlineShot: true);
        if (lapenshard == null) return;
        var bag = new List<Ms2.Ui.Items.Item>();
        foreach (int i in usable)
        {
            bool isWorn = false;
            foreach (var w in worn) if (w.Item2 == i) isWorn = true;
            if (isWorn || bag.Count == 24) continue;
            var it = Ms2.Ui.Items.Item.Create(t.Items, i, 1); it.Uid = 100 + bag.Count; bag.Add(it);
        }
        lapenshard.InventoryItems = _ => bag;
        lapenshard.OnPacket(new Ms2.Net.Packets.LapenshardMessage.Worn(worn.ToArray()));   // perf-ok: shot hook, runs once
    }

    /// <summary>--uigen-open lapenshardupgrade: the shot window on its upgrade tab with the first shard of the bag as the source.</summary>
    void OpenLapenshardUpgradeShot()
    {
        if (lapenshard == null || lapenshardMovie == null) return;
        var h = lapenshardMovie.Host;
        h.Set(h.Child("m_buttonBar"), "selectedIndex", 1);     // perf-ok: shot hook, runs once
        foreach (var tab in lapenshard.Tabs)
            if (tab is Ms2.Ui.Hud.LapenshardUpgradeTabPage up)
            {
                int idx = 0;       // the first source with an upgrade and ingredients
                for (int i = 0; i < up.SourceItems.Count; i++)
                    if (hudModel.Tables.Lapenshards.Get(up.SourceItems[i].ItemId) is { Next: not 0, MinCount: > 0 }) { idx = i; break; }
                up.OnCallback("OnSelectSourceItem", new object[] { (uint)idx });
            }
    }

    /// <summary>UILapenshardSystemDialog::vfunc_73 (@0x140c62000): the window opens once the constant's newbie or epic quest is
    /// rewarded (GMS2: its one quest); otherwise the system notice names the quest (<see cref="Ms2.Ui.Hud.LapenshardOpenGate"/>).</summary>
    bool LapenshardRefusesOpen(Ms2Godot.Net.LiveSession live)
    {
        var v = Ms2.Ui.Hud.LapenshardOpenGate.Check(hudModel.Tables.LapenShardOpenQuestID, id => live?.Quests.Get(id)?.State == 2,
            hudModel.Player.JobGroup, Ms2.Ui.InputKeyHandler.DebugMode, id => live?.ContentShutdown.IsShutdown(id) == true);
        if (v.Open) return false;
        if (v.NoticeId != 0)
            SystemNoticeText(Ms2.Ui.Hud.MessageBoxData.Common(v.NoticeId));
        else if (v.NoticeKey != null)
            SystemNoticeText(Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(v.NoticeKey), SessionQuestTable().QuestName(v.QuestId)));
        return true;
    }

    /// <summary>Opens the lapenshard window with its equip page when the feature (0xd3) allows; the worn table is the player state's
    /// and the session's lapenshard packets reach the page while it is open. An item that leaves the bag reaches the window's item events listener while it is open. The upgrade page's sale rate is the
    /// session's game event rule (CGameRule::GetLapenshardUpgradeSaleRate).</summary>
    void OpenLapenshard(bool offlineShot = false)
    {
        if (GuideRefusesOpen("LapenshardSystemDialog")) return;
        if (lapenshardMovie != null) { unwatchLapenshard?.Invoke(); unwatchLapenshard = null; lapenshardMovie.Host.Unload(); lapenshardMovie.QueueFree(); lapenshardMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new Ms2.Ui.Hud.LapenshardSystemController();
        if (!hudModel.IsFeatureEnabled(Ms2.Ui.Hud.LapenshardSystemController.FeatureId)) return;
        if (!offlineShot && LapenshardRefusesOpen(live)) return;
        c.AddTab(new Ms2.Ui.Hud.LapenshardEquipTabPage());
        var upgrade = new Ms2.Ui.Hud.LapenshardUpgradeTabPage
        {
            Mesos = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,   // DAT_143ab2898
            CountItems = (id, rank) => live?.ItemCount(id, rank) ?? 0,   // FUN_140a5f180: the items the character can use
            CountByTag = Ms2.Ui.Hud.LapenshardUpgradeTabPage.TagCounter(() => live?.Items.All, hudModel.Tables.Items, itemUse.Error),
            SaleRate = () => live?.LapenshardUpgradeSales.Rate ?? 0,
        };
        upgrade.SystemNoticeId += id => Ms2.Ui.Hud.MessageBoxQueue.ShowCommon(id, 0, null, "");
        c.AddTab(upgrade);
        c.InBattle = () => live?.SelfInBattle ?? false;
        c.FieldLimitsLapenshard = () => live?.FieldHasLimitContent(0x200) ?? false;  // uilapenshardsystemdialog.cpp:2036
        if (live != null) c.Send = p => { live.SendTalk(p); return true; };
        // FUN_140c60920's source: the inventory's category 0xd (the lapenshard tab), as the bag's own item copies, and its
        // bCheckUse: PC::CanUseItem of the own player on each item's packet record (expired, VIP and bound items stay out)
        if (live != null)
        {
            c.InventoryItems = cat => LapenshardBagItems(live, cat);
            c.Me = () => (live.CharacterId, live.Me.User?.Name ?? "");
            var use = new Ms2.Ui.Hud.PcItemUse.Pc { ServerTime = () => live.ServerTime };
            c.CanUseItem = Ms2.Ui.Hud.LapenshardSystemController.CanUseFrom(hudModel.Tables.Items, () =>
            {
                use.PcBangGrade = live.Me.User?.PcBangGrade ?? 0; use.PremiumTime = live.Me.PremiumTime;
                use.Manager = live.Wedding; use.CharacterId = live.CharacterId;
                return use;
            });
        }
        c.NoticeText += SystemNoticeText;
        c.NoticeCode += id => Ms2.Ui.Hud.MessageBoxQueue.ShowCommon(id, 0, null, "");   // FUN_140d73bc0(id, 0, 0, "")
        c.RegisterShortcut = skill => playerInfo?.AddSkillFromBook(skill);   // an equip slot's right click: FUN_14092fac0 on the page
        c.ItemSound += item => PlayItemSound(item?.Data);                    // LapenshardSlot's drag and send sounds
        Action<Ms2.Net.Packets.LapenshardMessage> onMsg = c.OnPacket;
        Action<Ms2.Net.Packets.EquipItem, bool> onItem = (it, moved) => c.OnItemEvent(it.Id, moved);   // vfunc_65 FUN_1419cae20
        if (live != null) { live.LapenshardReceived += onMsg; live.Items.Removed += onItem; }
        Action unwatch = () => { if (live != null) { live.LapenshardReceived -= onMsg; live.Items.Removed -= onItem; } };   // vfunc_67 FUN_1419caeb0
        unwatchLapenshard = unwatch;
        c.Unloaded += () =>
        {
            unwatch();
            if (unwatchLapenshard == unwatch) unwatchLapenshard = null;
            lapenshardMovie?.Host.Unload();
            lapenshardMovie?.QueueFree();
            lapenshardMovie = null;
        };
        lapenshard = c;
        lapenshardMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(lapenshardMovie);
    }

    // ---- adventure level: uiadventureleveldialog run by its own ActionScript, UIAdventureLevelDialog's C++ side as AdventureLevelController

    MovieDialog adventureLevelMovie;
    Ms2.Ui.Hud.AdventureLevelController adventureLevel;     // the new dialog (0x4f67) with feature 0xfb, else the older 0x4f87
    Ms2.Ui.Hud.AdventureLevelExpBarController adventureBar;
    Action unwatchPrestige;
    static Ms2.Ui.Hud.AdventureLevelTable adventureLevelTable;     // CAdventureLevelTable, read once

    /// <summary>CUIService::ToggleDialog(0x4f67), or 0x4f87 without feature 0xfb: the game menu's adventure level dialog and the adventure bar's click.</summary>
    void ToggleAdventureLevel()
    {
        if (adventureLevelMovie != null && adventureLevel?.IsClosed == false) adventureLevel.Close();
        else OpenAdventureLevel();
    }

    /// <summary>
    /// Opens the adventure level dialog over table/adventurelevelreward.xml, adventurelevelability.xml and, with feature
    /// 0xfb, adventurelevelmission.xml, the player's adventure data (the Prestige packets, <see cref="WatchPrestige"/>) and
    /// the own buff list. A reward claim sends Prestige mode 3 or 5 on a live session.
    /// </summary>
    void OpenAdventureLevel(bool? asNew = null)
    {
        bool newDialog = asNew ?? hudModel.IsFeatureEnabled(Ms2.Ui.Hud.AdventureLevelTable.MissionFeature);
        if (adventureLevel != null && (adventureLevel is Ms2.Ui.Hud.AdventureLevelOldController) == newDialog) adventureLevel = null;
        if (GuideRefusesOpen(newDialog ? "AdventureLevelDialog" : "AdventureLevelOldDialog")) return;
        if (adventureLevelMovie != null) { adventureLevelMovie.Host.Unload(); adventureLevelMovie.QueueFree(); adventureLevelMovie = null; }
        if (adventureLevel == null)
        {
            adventureLevel = newDialog ? new Ms2.Ui.Hud.AdventureLevelController() : new Ms2.Ui.Hud.AdventureLevelOldController();
            adventureLevel.Table = AdventureLevelTable();
            adventureLevel.HasEnabledBuff = (id, level) => ownBuffs?.Buffs.Any(b => b.Enabled != 0 && b.Id == id && (level == 0 || b.Level == level)) == true;   // perf-ok: the reward rows' buff check, run when the window fills its rows, not per frame
            adventureLevel.SendClaimLevel += level =>
            {
                if (Ms2Godot.Net.LiveSession.Instance is { } live) live.SendTalk(new Ms2.Net.Packets.PrestigeLevelRewardRequest(level));
                else GD.Print($"adventure level: reward of level {level} not sent (offline)");
            };
            adventureLevel.SendClaimMission += mission =>
            {
                if (Ms2Godot.Net.LiveSession.Instance is { } live) live.SendTalk(new Ms2.Net.Packets.PrestigeMissionRewardRequest(mission));
                else GD.Print($"adventure level: reward of mission {mission} not sent (offline)");
            };
            adventureLevel.Unloaded += () =>
            {
                adventureLevelMovie?.Host.Unload();
                adventureLevelMovie?.QueueFree();
                adventureLevelMovie = null;
                gameMenu?.OnDialogClosed(hudModel.IsFeatureEnabled(Ms2.Ui.Hud.AdventureLevelTable.MissionFeature) ? 0x4f67 : 0x4f87);
            };
        }
        adventureLevelMovie = new MovieDialog(assets, adventureLevel, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(adventureLevelMovie);
        gameMenu?.OnDialogOpened(hudModel.IsFeatureEnabled(Ms2.Ui.Hud.AdventureLevelTable.MissionFeature) ? 0x4f67 : 0x4f87);
    }

    Ms2.Ui.Hud.AdventureLevelTable AdventureLevelTable() =>
        adventureLevelTable ??= Ms2.Ui.Hud.AdventureLevelTable.Load(assets.Table("table/adventurelevelreward.xml"),
            assets.Table("table/adventurelevelability.xml"),
            hudModel.IsFeatureEnabled(Ms2.Ui.Hud.AdventureLevelTable.MissionFeature) ? assets.Table("table/adventurelevelmission.xml") : null,
            e => Ms2.Ui.FeatureElements.IsAvailable(assets.Packs, e),
            hudModel.IsFeatureEnabled(Ms2.Ui.Hud.AdventureLevelTable.MissionFeature), hudModel.Tables.Additional);

    /// <summary>
    /// The HUD's part of CSceneStateGame::OnPrestige (scenestategame.cpp:8815-8955) for each live Prestige packet. The
    /// session already wrote the adventure data (LiveSession.Adventure, the client's globals) and the PCs' levels, so this
    /// HUD only reacts, and a new HUD after a field move starts from the session's data:
    /// <list type="bullet">
    /// <item>1: the status event 0x12, then the bar's SetPoint(gain);</item>
    /// <item>2: for the local player the level, the status event 0x11; for any PC the bar's SetPoint(0) (:8833 and :8853
    /// break to it);</item>
    /// <item>0: the bar's SetPoint(0);</item>
    /// <item>4 with result 1: with feature 0xfb the open dialog's level guide (no SetPoint: the case returns);</item>
    /// <item>7 with feature 0xfb: the open dialog's mission list, then, with the game menu, SetPoint(0) (:8917-8926);</item>
    /// <item>6 with feature 0xfb and result 1: the open dialog's mission list, then SetPoint(0) (:8945-8950).</item>
    /// </list>
    /// Kind 1's chat line (FUN_1413610f0) is here; kind 2's effect is the session's, its own PC's reward notice and system
    /// text are <see cref="OwnAdventureLevelUp"/>; after kinds 4 and 7 the game menu's count of 0x4f67 (FUN_141938ae0).
    /// Without feature 0xfb (on in the KMS2, GMS2 and restore data) kind 4 refreshes the older dialog 0x4f87 and its count instead.
    /// </summary>
    void WatchPrestige()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        Action<Ms2.Net.Packets.PrestigeMessage> onPrestige = m => ApplyPrestige(m, live.Me.ObjectId);
        live.PrestigeReceived += onPrestige;
        var unwatchLevel = WatchLevel(live);
        unwatchPrestige = () => { live.PrestigeReceived -= onPrestige; unwatchLevel(); };
    }

    Action unwatchMeso;
    Ms2.Ui.Hud.CurrencyFeed currencyFeed;

    Ms2.Ui.Hud.CurrencyFeed MakeCurrencyFeed() => new(hudModel)
    {
        Sound = key => FieldAudio.Instance?.PlayUi(key),
        Line = (text, kind) => ChatLog.AddSystemLine(text, kind),
        Notice = SystemNoticeText,
        MeratNotice = v => EnsureRewardNotify().ShowMeratNotice(v),
        MeratRedNotice = v => EnsureRewardNotify().ShowMeratRedNotice(v),
        TokenMoneyNotice = (type, delta) => EnsureRewardNotify().NotifyChangedTokenMoney(type, delta),
    };

    /// <summary>The upper HUD runs on its own model: the balances the feed stored on the HUD player go to it and its status event follows
    /// (NotifyStatusChanged 0xb / 0xd, scenestategame.cpp:7089), so its merat text updates.</summary>
    void MirrorMerat(bool red, long delta = 0)
    {
        if (upperHudModel == null || hudModel == null) return;
        var from = hudModel.Player; var to = upperHudModel.Player;
        to.Merats = from.Merats; to.RedMerat = from.RedMerat;
        System.Array.Copy(from.MeratWallet, to.MeratWallet, 4);
        upperHudModel.Notify(red ? Ms2.Ui.StatusEvent.RedMerat : Ms2.Ui.StatusEvent.Merat, delta);
    }

    /// <summary>NotifyChangedTokenMoney reaches the upper HUD too (UIUpperHudDialog::OnTokenMoneyChanged, uiupperhuddialog.cpp:585): the
    /// token balances the feed stored go to its model and the event follows with the amount, so the token pocket icon's effect plays.</summary>
    void MirrorTokens(long delta)
    {
        if (upperHudModel == null || hudModel == null) return;
        foreach (var kv in hudModel.Player.Tokens) upperHudModel.Player.Tokens[kv.Key] = kv.Value;
        upperHudModel.Notify(Ms2.Ui.StatusEvent.TokenMoney, delta);
    }

    /// <summary>--uigen-open currency: the Meret and token packets' effects once, as the live receives run them.</summary>
    void CurrencyShot()
    {
        var feed = currencyFeed ??= MakeCurrencyFeed();
        var meret = new Ms2.Net.Packets.MeretUpdate(1200, 0, 0, 0, 500);
        feed.OnMeret(meret);
        MirrorMerat(false, meret.Delta);
        var token = new Ms2.Net.Packets.CurrencyTokenUpdate(5, 1990, 150, 0, 40);
        feed.OnCurrencyToken(token);
        MirrorTokens(token.Delta);
    }

    WebOpenRouter webOpen;

    /// <summary>OnWebOpen's router: ranking dialog 0x4f24, the web browser, and the world service's external open on the next frame.</summary>
    WebOpenRouter WebOpen => webOpen ??= MakeWebOpenRouter();

    WebOpenRouter MakeWebOpenRouter()
    {
        var r = new WebOpenRouter
        {
            FeatureEnabled = hudModel.IsFeatureEnabled,
            ExpandUrlPrefix = WebBrowser.Service.ExpandUrlPrefix,
            OpenRankingByUrl = url => { EnsureGameRanking().SelectCategoryByUrl(url); OpenGameRanking(null); return true; },
            Navigate = WebBrowser.Navigate,
            OpenExternal = WebBrowser.OpenExternal,
        };
        var tick = Callable.From(r.Tick);
        r.ScheduleTick = () => tick.CallDeferred();
        return r;
    }

    NewsNotificationRouter MakeNewsRouterFor()
    {
        var r = newsRouter;
        // UIWebBrowser::vfunc_89: the token opens the maview page in the open window
        r.Register(NewsNotificationRouter.WebBrowser, token => { if (WebBrowserLoaded) webBrowser.OpenPage(token); });
        r.Register(NewsNotificationRouter.Notice, token => (notice?.Host.Controller as NoticeDialogController)?.OpenUrl(token));
        r.Register(NewsNotificationRouter.Popup, token => { if (WebPopupLoaded) webPopup.OpenPage(token); });
        r.Register(NewsNotificationRouter.VisitorsBook, token => { if (VisitorsBookOpen) visitorsBook.OpenUrl(token); });
        return r;
    }

    SmartPushNotices smartPushNotices;

    SmartPushNotices SmartPushNotices => smartPushNotices ??= new SmartPushNotices(
        hudModel.Tables.SmartPush, key => hudModel.Tables.Common(key) ?? "",
        (id, level) => hudModel.Tables.AdditionalDescription((uint)id, level, "name") ?? "",
        sharedGatherCounts: Ms2Godot.Net.LiveSession.Instance?.Mastery.Gathering)
    {
        SystemNotice = SystemNoticeText,
        RecipeOf = actionValue => Ms2Godot.Net.LiveSession.Instance?.FindAutoInteractionRecipeForSmartPush(actionValue) ?? 0,
        RecipeName = id => hudModel.Tables.MasteryRecipeName(id),
        // CSmartPushAutoInteraction::vfunc_4 (smartpush.cpp:1101): ShowSystemNotice(..., 3, 1)
        MasteryNotice = text => SystemNoticeText(text, Ms2.Ui.Hud.SystemTextController.Info),
        GatherAdded = (recipe, _) =>
        {
            if (hudModel.Tables.MasteryRecipes.Find(recipe) is { } r)
                mastery?.SetPendingSub(r.Type);
        },
        ShowBox = MessageBoxQueue.Show,
        ChargeFeature = () => hudModel?.IsFeatureEnabled(0xc2) == true,
        MeratMarketClosing = () => hudModel?.MeratMarketClosing == true,
        SendAnswer = (id, n1c, accept) => Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.SmartPushAnswer(id, n1c, accept)),
        // STILL-OPEN: the charge page (a web page) is not drawn
        ChargeRequested = _ => { },
    };

    /// <summary>OnSmartPush (:7335): a position (id, value) goes to the push with that id (FUN_140dd86a0, vfunc_4); mode 1 asks
    /// about the lack of merat (ShowLackMeratAsk); another mode shows its string as a centre notice (FUN_141275260).</summary>
    void OnSmartPush(Ms2.Net.Packets.SmartPushMessage m)
    {
        if (m.Positional) { SmartPushNotices.OnPositional(m.X, m.Y); return; }
        if (m.Mode == 1) { SmartPushNotices.ShowLackMeratAsk(); return; }
        string text = hudModel.Tables.Common(m.StringId);
        if (!string.IsNullOrEmpty(text)) SystemNoticeText(text);
    }

    /// <summary>The Meso packets' chat line (OnMeso, scenestategame.cpp:7019); the balance reaches the HUD through the live
    /// player (status event 8).</summary>
    void WatchMeso()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        Action<long, int> onMeso = (delta, kind) => MesoLine(delta, kind);
        live.MesoChanged += onMeso;
        Action<Ms2.Net.Packets.ItemDropNotice> onDrop = n => ChatLog.AddItemDropNotice(n.Name, n.ItemId, n.Grade, n.Uid);
        live.ItemDropNoticed += onDrop;
        Action<Ms2.Net.Packets.BossKillNotice> onBossKill = n => ChatLog.AddBossKillNotice(n.Killer, n.NpcId);
        Action<Ms2.Net.Packets.BossAssistNotice> onBossAssist = n => ChatLog.AddBossAssistNotice(n.NpcId);
        live.BossKillNoticed += onBossKill; live.BossAssistNoticed += onBossAssist;
        currencyFeed = MakeCurrencyFeed();
        Action<Ms2.Net.Packets.MeretUpdate> onMeret = m => { currencyFeed.OnMeret(m); MirrorMerat(false, m.Delta); };
        Action<long, long> onCashBalance = (balance, delta) => { currencyFeed.OnCashBalance(balance, delta); MirrorMerat(false); };
        Action<Ms2.Net.Packets.MeretUseUpdate> onMeretUse = m => { currencyFeed.OnMeretUse(m); MirrorMerat(true); };
        Action<Ms2.Net.Packets.CurrencyTokenUpdate> onToken = m => { currencyFeed.OnCurrencyToken(m); MirrorTokens(m.Delta); };
        Action<Ms2.Net.Packets.SystemSound> onSound = m => { if (m.Key.Length > 0) FieldAudio.Instance?.PlayUi(m.Key); };
        Action<Ms2.Net.Packets.SmartPushMessage> onPush = OnSmartPush;
        // NotifyLearnEmotion (scenestategame.cpp:2561) reaches UIRewardNotify::OnNotifyLearnEmotion
        Action<int> onEmotion = id => EnsureRewardNotify().OnLearnEmotion(id);
        live.Emotions.Learned += onEmotion;
        live.MeretReceived += onMeret; live.CashBalanceReceived += onCashBalance; live.MeretUseReceived += onMeretUse; live.CurrencyTokenReceived += onToken;
        live.SystemSoundReceived += onSound; live.SmartPushReceived += onPush;
        var news = MakeNewsRouterFor();
        Action<Ms2.Net.Packets.NewsNotification> onNews = news.Handle;
        Action<Ms2.Net.Packets.NoticeDialogMessage> onNotice = m => (notice?.Host.Controller as NoticeDialogController)?.OnNoticeDialog(m.Flag, (uint)Time.GetTicksMsec(), noticeOpenTicks);
        Action<Ms2.Net.Packets.WebOpenMessage> onWebOpen = m => WebOpen.Handle(m.Type, m.Url);
        Action<string> onItemNotifyDialog = OpenGuideDialogByName;   // CSceneStateGame::OnItemUse mode 4 (scenestategame.cpp:8629-8630): Unk_GaGetUIByName(notifyDlg)->FUN_141924680()
        live.NewsNotificationReceived += onNews; live.NoticeDialogReceived += onNotice;
        live.WebOpenReceived += onWebOpen;
        live.ItemNotifyDialog += onItemNotifyDialog;
        unwatchMeso = () =>
        {
            live.MesoChanged -= onMeso; live.ItemDropNoticed -= onDrop; live.BossKillNoticed -= onBossKill; live.BossAssistNoticed -= onBossAssist; live.Emotions.Learned -= onEmotion;
            live.MeretReceived -= onMeret; live.CashBalanceReceived -= onCashBalance; live.MeretUseReceived -= onMeretUse; live.CurrencyTokenReceived -= onToken;
            live.SystemSoundReceived -= onSound; live.SmartPushReceived -= onPush;
            live.NewsNotificationReceived -= onNews; live.NoticeDialogReceived -= onNotice;
            live.WebOpenReceived -= onWebOpen;
            live.ItemNotifyDialog -= onItemNotifyDialog;
        };
    }

    /// <summary>
    /// FUN_1413612c0 (uiworldshareinfoeventlistener.cpp:225-245): a gain is s_msg_take_meso (FormatStringId 0x2c3), a loss
    /// s_msg_consume_meso (0x2c4), each with the grouped amount (FUN_1409404f0), as a chat line of kind 5 (FUN_1412751b0,
    /// the Require "meso" switch); nothing for 0. Gains of kind 0x15 or 0xea61 append s_msg_take_pcbang (0x2c5) when the
    /// local PC holds the server-applied PC bang buff with SA type 2 (<see cref="Ms2.Ui.Hud.MesoChatLine.Format"/>).
    /// </summary>
    void MesoLine(long delta, int kind)
    {
        if (delta == 0) return;
        var c = World.FieldContents.Constants(assets.Packs);
        uint effId = (uint)c.Int("PCBangAdditionalEffectID", (int)Ms2.Ui.Hud.MesoChatLine.DefaultPcBangEffectId);
        uint expFlag = (uint)c.Int("PCBangAdditionalEffectExp", (int)Ms2.Ui.Hud.MesoChatLine.DefaultPcBangExpFlag);
        uint mesoFlag = (uint)c.Int("PCBangAdditionalEffectMeso", (int)Ms2.Ui.Hud.MesoChatLine.DefaultPcBangMesoFlag);
        byte flags = Ms2Godot.Net.LiveSession.Instance?.OwnBuffList?.PcBangBonusFlags(effId, expFlag, mesoFlag) ?? 0;
        string text = Ms2.Ui.Hud.MesoChatLine.Format(delta, kind, flags, mesoFlag, hudModel.Tables.Common);
        if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, Ms2.Ui.Hud.TalkKind.Meso);
    }

    void ApplyPrestige(Ms2.Net.Packets.PrestigeMessage m, int selfObject)
    {
        var p = hudModel.Player;
        bool missions = hudModel.IsFeatureEnabled(Ms2.Ui.Hud.AdventureLevelTable.MissionFeature);
        bool open = adventureLevelMovie != null && adventureLevel?.IsClosed == false;
        switch (m)
        {
            case Ms2.Net.Packets.PrestigeMessage.ExpGain g:
                hudModel.Notify(Ms2.Ui.StatusEvent.AdventureExp);
                AdventureExpLine(g.Gain);             // FUN_1413610f0 (:8825)
                adventureBar?.SetPoint(g.Gain);
                break;
            case Ms2.Net.Packets.PrestigeMessage.LevelUp u:
                if (u.ObjectId == selfObject)
                {
                    p.AdventureLevel = u.Value;
                    hudModel.Notify(Ms2.Ui.StatusEvent.AdventureLevel);
                }
                adventureBar?.SetPoint(0);
                break;
            case Ms2.Net.Packets.PrestigeMessage.Loaded:
                adventureBar?.SetPoint(0);
                break;
            case Ms2.Net.Packets.PrestigeMessage.ClaimResult c:
                if (c.Result != 1) break;
                // :8871-8897: the feature's dialog is found by FindObject, open or not (0x4f67 is made at start by
                // CreateAllDialogs); its RefreshLevelGuide, then the menu count, which a closed window updates too
                if (!missions && adventureLevel is not Ms2.Ui.Hud.AdventureLevelOldController) break;
                if (open) adventureLevel.RefreshLevelGuide();
                gameMenu?.UpdateNotifyCount(missions ? 0x4f67 : 0x4f87);
                break;
            case Ms2.Net.Packets.PrestigeMessage.MissionList ml:
                if (!missions || ml.Result != 1 || !open) break;
                adventureLevel.RefreshMissionList();
                if (ml.Kind == 7 && gameMenuMovie == null) break;
                if (ml.Kind == 7) gameMenu?.UpdateNotifyCount(0x4f67);   // :8923-8926 FUN_141938ae0(0x4f67, 0)
                adventureBar?.SetPoint(0);
                break;
        }
    }


    // ---- HP/SP orb, skill slots and the EXP bar: their movies --------------------------------------------------------

    UiModel hudModel;
    AlignWidgetManager alignWidgets;
    MovieDialog playerInfoMovie, expBarMovie, adventureBarMovie;
    Ms2.Ui.Skills.CooldownFeedbackTracker cooldownFeedbackTracker;
    QuickSlotFeedbackOverlay quickSlotFeedbackOverlay;

    /// <summary>
    /// A model for the field's movies: the tables, and the features as the client runs them (CFeatureManager by id and by
    /// name: table/feature.xml within the Live server level, <see cref="Ms2.Ui.LobbyFeatures"/>). The text link methods of
    /// UIObject::vfunc_45 (uiobject.cpp:131-183) and the tables their gates read are wired here too. A dialog that reads the
    /// local player (WorldService::GetLocalPlayer: BuildNpcRewardPreview's boss tooltip items) passes the HUD's model as
    /// <paramref name="localPlayerOf"/>, so the model has the same player and the same "a local player exists" answer.
    /// </summary>
    UiModel NewModel(UiModel localPlayerOf = null)
    {
        var model = StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language), localPlayerOf)
        {
            FeatureEnabledByName = f => Ms2.Ui.LobbyFeatures.IsEnabled(assets.Packs, f),
            MenuButtonLabels = MenuButtonLabelsOption,   // our "Show button labels" (null: feature 0xc4 decides)
            OpenExternalWeb = WebBrowser.OpenExternal,   // UIObject::vfunc_45 "externalWeb"
            BlockManager = () => Ms2Godot.Net.LiveSession.Instance?.Blocks,   // GetBlockManager()
            OpenWebPage = WebBrowser.Navigate,           // UIObject::vfunc_45 "webPage"
            OpenWorldMapAtField = LinkOpenWorldMap,      // UIObject::vfunc_45 "worldmap"
            QuestLinkAvailable = LinkQuestAvailable,     // UIObject::vfunc_45 "quest" -> HasAvailable
            OpenQuestLogAtQuest = LinkOpenQuestLog,      // UIObject::vfunc_45 "quest" -> FocusQuest + open
            OpenDictionaryTabWithSearch = LinkOpenDictionary,   // UIObject::vfunc_45 "itemdictionary" / "npcdictionary"
            NpcFriendly = id => World.FieldContents.Npcs(assets.Packs).Find(id)?.Friendly,   // FindNpcData
            OpenDungeonRoom = LinkOpenDungeonRoom,       // UIObject::vfunc_45 "dungeon" -> OpenRoom
            OpenPetCollectGroup = id => { if (PetSystemOpen) petSystem.OpenCollectTab(id); else OpenPetSystem(id); },   // "petCollectGroup" (uipetsystemdialog.cpp:226-240)
            BottomHudMargin = BottomHudSnapMargin,
        });
        model.ShowCommonNotice = key => SystemNoticeText(model.Tables.Common(key));
        return model;
    }

    float BottomHudSnapMargin() =>
        MovieDialog.IsViewShown(playerInfoMovie) || MovieDialog.IsViewShown(expBarMovie) ? 78f : 0f;

    // ---- the UIObject::vfunc_45 text links (uiobject.cpp:131-183) the models above call ----

    /// <summary>UIObject::vfunc_45 "worldmap" (uiobject.cpp:131-137): the world map opens with the link's field pending
    /// (UIWorldMapDialog::SetPendingField, then the open); a map already open takes the field.</summary>
    void LinkOpenWorldMap(int field)
    {
        if (!WorldMapOpen) OpenWorldMap();
        if (field != 0) worldMapSide?.SetPendingField((uint)field);
    }

    /// <summary>UIObject::vfunc_45 "quest" (uiobject.cpp:138-148): UIQuestDialog::HasAvailable of the link's quest, over the
    /// open log's state or the field's quest source.</summary>
    bool LinkQuestAvailable(int questId) => (questLogSide?.Log ?? QuestLogSource())?.HasAvailable(questId) ?? false;

    /// <summary>UIObject::vfunc_45 "quest": an open log focuses the quest (FocusQuest); a shut one opens on it (m_188 read
    /// at its load).</summary>
    void LinkOpenQuestLog(int questId)
    {
        if (questLog is not null && questLogSide is { IsClosed: false }) { questLogSide.FocusQuest(questId); return; }
        OpenQuestLog(questId);
    }

    /// <summary>UIObject::vfunc_45 "itemdictionary" / "npcdictionary" (uiobject.cpp:149-168): the dictionary on the tab with
    /// the search text, the first row selected (UIGameDictionaryDialog::OpenTabWithSearch(tab, text, 1)).</summary>
    void LinkOpenDictionary(int tab, string search)
    {
        if (gameDictionary != null && gameDictionaryMovie != null && !gameDictionary.IsClosed)
        {
            gameDictionary.OpenTabWithSearch(tab, search, true);
            return;
        }
        OpenGameDictionary(tab, search);
    }

    /// <summary>UIObject::vfunc_45 "dungeon" (uiobject.cpp:175-183): the dungeon room window on the room (OpenRoom, the id
    /// of the link), closed and reopened when open; an id without a room opens it on its first group.</summary>
    void LinkOpenDungeonRoom(int room) => OpenDungeonRoom(c => { c.OpenRoom(unchecked((uint)room)); return true; });


    /// <summary>The inputs of the reserved words that read the game state (reservedwordtable.cpp: Rw_Quest, Rw_Key, Rw_MyPCHp,
    /// Rw_MyPCLevel, Rw_PenaltyPrice, Rw_RouletteTotal / Current / Prev): the roulette words read the open roulette dialog's spins.
    /// The words are the shared tables', which outlive the HUD: it takes its own back when it leaves.</summary>
    void WireReservedWordState(Ms2.Formats.World.ReservedWords words)
    {
        sinks.Own(v => words.QuestName = v, () => words.QuestName, (Func<int, string>)(id => FameQuests().QuestName(id)));
        sinks.Own(v => words.Roulette = v, () => words.Roulette, (Func<(int Count, int Index)?>)(() => RouletteOpen && Ms2Godot.Net.LiveSession.Instance is { } rl ? (rl.Roulette.Spins.Count, rl.Roulette.SpinIndex) : null));
        sinks.Own(v => words.KeyName = v, () => words.KeyName, (Func<int, string>)(id => hudModel.Keys?.ActionName(id) ?? ""));
        sinks.Own(v => words.LocalPlayerHp = v, () => words.LocalPlayerHp, (Func<int?>)(() => Ms2Godot.Net.LiveSession.Instance is { } live ? (int)live.Me.Stats2[Ms2.Net.Packets.PlayerStat.Health] : null));   // current stat row 4
        sinks.Own(v => words.LocalPlayerLevel = v, () => words.LocalPlayerLevel, (Func<int?>)(() => Ms2Godot.Net.LiveSession.Instance?.Me.User?.Level));
        sinks.Own(v => words.PenaltyPrice = v, () => words.PenaltyPrice, (Func<int?>)(() =>
        {
            // CLua::CalcResolvePaneltyPrice(level, CFieldData::GetShadowContinent): nothing without a player or field data
            if (Ms2Godot.Net.LiveSession.Instance is not { } live || live.Me.User is not { } me || live.FieldId is not int field) return null;
            try
            {
                if (FieldData.FindById(assets.Packs, field) is not { } fd) return null;
                pkZoneShadows ??= PortalAction.ContinentShadows(assets.Packs);
                pkZoneShadows.TryGetValue(fd.ContinentCode, out int shadow);
                return TalkCinematicController.ResolvePenaltyPrice((ushort)me.Level, shadow);
            }
            catch (Exception ex) { GD.PushWarning($"penalty price: {ex.Message}"); return null; }
        }));
    }

    /// <summary>OnServerEnter (scenestategame.cpp:2087-2104): the 4 merat wallet kinds (FUN_1409304d0), the red merat balance, then
    /// the token currencies 4, 5, 6, 7, 0xc, 0xd, 0xe, 0xf, 0x10 (DAT_143ab28b0..28f0). Live, the four merat kinds are the session
    /// character's (ServerEnter, then every Meret since, even one that came before this scene), so a window built late reads the
    /// last value; offline they are the stub's.</summary>
    void SeedWallet(Ms2.Ui.PlayerState p)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) p.SeedMerats(live.Me);
        else if (data.Wallet is { Length: >= 4 } offline) { System.Array.Copy(offline, p.MeratWallet, 4); p.Merats = Ms2.Ui.Shop.CurrencyWallet.Merat(p); }
        else p.Merats = data.Merets;
        if (data.Wallet is not { Length: >= 14 } w) return;
        p.RedMerat = w[4];
        int[] tokens = { 4, 5, 6, 7, 0xc, 0xd, 0xe, 0xf, 0x10 };
        for (int i = 0; i < tokens.Length; i++) p.Tokens[tokens[i]] = w[5 + i];
    }

    /// <summary>The HUD movies' model: the tables, features, key tables and the player.</summary>
    void HudModel()
    {
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the HUD movies run interpreted");
        hudModel = NewModel();
        sinks.Own(v => MovieLayerHost.Layers.FeatureEnabled = v, () => MovieLayerHost.Layers.FeatureEnabled, hudModel.IsFeatureEnabled);   // the adventure level bar's layer (feature 0xbd)
        hudModel.HasLocalPlayer = true;     // the HUD runs in a field, where WorldService::GetLocalPlayer is the MyPC
        var words = hudModel.Tables.ReservedWords;
        sinks.Own(v => words.LocalPlayerGender = v, () => words.LocalPlayerGender, (Func<int?>)(() => Ms2Godot.Net.LiveSession.Instance is { } live ? live.Me.User?.Gender : hudModel.HasLocalPlayer ? hudModel.Player.Gender : null));   // Rw_Gender
        hudModel.ContentShutdown = id => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(id) == true;
        hudModel.CanBreakItem = it => Ms2Godot.Net.LiveSession.Instance is { } l && WireBreakManager(l).CanBreakItem(it);   // CItemBreakManager::CanBreakItem
        hudModel.ItemIdInQuests = id => questTable == null || questTable.QuestIdsByKey((uint)id, 0).Count != 0 || questTable.QuestIdsByKey((uint)id, 1).Count != 0;
        hudModel.SkillTooltipPlayer = () => { QuickSlotWorld(); return SkillTooltipPlayer(slotJobs); };   // a skill book's skill side
        hudModel.QuestItemLinks = ItemQuestLinks;    // CQuestManager::GetQuestItemLinks, an item tooltip's quest line
        // an install item's guide lines: the own housing grade, CAchieveManager::IsGradeCleared, GetRequireAchieveText
        hudModel.HousingGrade = () => Ms2Godot.Net.LiveSession.Instance?.Housing.Grade ?? 0;
        hudModel.IsAchieveGradeCleared = (id, grade) => Ms2Godot.Net.LiveSession.Instance?.Achieves.IsGradeCleared(id, grade) == true;
        hudModel.RequireAchieveText = (id, grade) => Ms2Godot.Net.LiveSession.Instance is { } s ? AchieveTextsFor(s.Achieves).RequireText(id, grade) : "";
        hudModel.AchieveTime = (id, grade) => Ms2Godot.Net.LiveSession.Instance is { } s ? (s.Achieves.Find(id)?.GetValue(grade) ?? 0, s.ServerTime) : default;
        hudModel.CompareOtherHand = static () => Input.IsKeyPressed(Key.Shift);
        int scoreItem = 0;
        hudModel.MusicScoreItem = () => scoreItem != 0 ? scoreItem
            : scoreItem = (int)FeatureElements.Constants(assets.Packs).UInt("UgcMarketNewMusicScoreItemID", 35100001u);
        // an install item's tooltip price: the SaleHousing events (CGameRule::FUN_14047bc50) and a maid's owned count (FUN_141901d20)
        hudModel.HousingSalePrice = (filter, type, price) => Ms2Godot.Net.LiveSession.Instance is { } sale ? sale.SaleHousings.SalePrice(filter, type, price) : price;
        hudModel.CubeOwnedCount = (id, uid, ugc) => Ms2Godot.Net.LiveSession.Instance is { } owned
            ? new Ms2.Ui.Hud.CubePaletteContext { Tables = hudModel.Tables, Stock = owned.Furnishing }.OwnedCount(id, uid, ugc) : 0;
        // a bag item's guide text: the stock (with the placed cubes while building), the visited house and a billboard's levels
        hudModel.CubeStockCount = (id, uid, ugc) => Ms2Godot.Net.LiveSession.Instance is { } stock
            ? new Ms2.Ui.Hud.CubePaletteContext
            {
                Tables = hudModel.Tables, Stock = stock.Furnishing, PlotMode = () => stock.CubeMap?.PlotMode ?? 0,
                PlacedById = i => player?.Cubes?.Cells?.CountCubesByItemId(i) ?? 0,
                PlacedByIdAndOwner = (i, look) => player?.Cubes?.Cells?.CountCubesByItemIdAndOwner(i, look) ?? 0,
                PlacedByUid = i => player?.Cubes?.Cells?.HasInstance(i) ?? 0,
            }.StockAndPlacedCount(id, uid, ugc) : 0;
        hudModel.Housing = () => Ms2Godot.Net.LiveSession.Instance?.Housing;
        hudModel.SpammerMinLevels = () => Ms2Godot.Net.LiveSession.Instance is { } spam ? (spam.SpammerMinLevel, spam.SpammerMinAdventureLevel) : default;
        // the VIP and wedding limit rows, the UGC market line, a maid item's lines, a blueprint's picture and the break dialogs
        hudModel.IsVip = () => Ms2Godot.Net.LiveSession.Instance is { } vip && vip.Me.PremiumTime > vip.ServerTime;
        hudModel.IsWeddingInProgress = () => Ms2Godot.Net.LiveSession.Instance?.Wedding.IsInProgress == true;
        hudModel.OwnAccountId = () => Ms2Godot.Net.LiveSession.Instance?.OwnAccountId ?? 0;
        hudModel.Maids = () => Ms2Godot.Net.LiveSession.Instance?.Maids;
        hudModel.UgcBlueprintImage = url =>
            Ms2Godot.Net.ProfileImageService.ProductIcons.Request(Ms2.Ui.UgcProductIcons.BlueprintImageKind, url, out string picture, out _) ? null : picture;
        hudModel.IsItemBreakDialogOpen = id => ItemBreakOpen && itemBreak.Id == id;
        hudModel.QuestSource = SessionQuestTable;
        hudModel.LocalPlayer = () =>
        {
            var live = Ms2Godot.Net.LiveSession.Instance;
            return (live != null ? live.Me : OfflineMe()).ToPcInfo(live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        };
        // UIAlignWidgetManager::LoadWidgets (uiservice.cpp:1941): table/alignwidget.xml, one manager for the scene
        hudModel.AlignWidgets = alignWidgets ??= AlignWidgetManager.Load(assets.Table("table/alignwidget.xml")?.Root);
        hudModel.Keys = new KeyTable(assets.Packs, assets.Language)
        {
            // CKeyTable::GetKeySkillId (keytable.cpp:1418): type 2 keys list by korDynamicAction.xml, type 1 keys go quiet
            // while the guide restricts limit 8 (notice 0x888)
            DynamicActionListed = id => id > 0 && hudModel.Tables.DynamicActionReserved((uint)id) != null,
            ShortcutsRestricted = () => Ms2.Ui.Guide.GuideManager.Current?.IsRestricted(Ms2.Ui.Guide.GuideLimit.ItemUse) == true,
            ShortcutsRestrictedNotice = () => SystemNotice("s_tutorial_shortcutkey_limit"),
            WeaponSkill = id => castKeyWorld != null ? (int)castKeyWorld.WeaponSkill((uint)id) : id,
            // GetKeyName's game pad icons: feature 0xb5 and GetPadKindName's pad kind
            PadFeature = PadFeature,
            PadKind = () => GameOptionHost.DetectPadKind(PadFeature()),
            PadStyle = static () => Settings.PadPromptStyle,
            PadModelOf = static () => Ms2Godot.Movement.PadPoll.Model,
            PadCheckLog = static line => GD.Print(line),
        };
        // GetKeyTable() and GetGamepadState(CGameOption)->m_bUse: the prompts outside a dialog name this table's keys, the
        // pad's while the pad option is on (the option, not PadPoll, so the prompts agree with SlotExpand and GamePadMode)
        KeyTable.Game = hudModel.Keys;
        KeyTable.GamepadUse = static () => GameOptions.GamePad.Use;
        WireReservedWordState(hudModel.Tables.ReservedWords);
        // the server's key table when live (OnKeyTable), else the packet a new character gets
        hudModel.ServerKeys = Ms2Godot.Net.LiveSession.Instance?.KeyTable is { Loaded: true } live ? live
            : quickSlotShot != null ? QuickSlotShotTable(quickSlotShot) : UiFixture.NewCharacterKeyTable();
        // the pad file load of the first table sends the keys (keytable.cpp:560): the sender is on before it
        if (Ms2Godot.Net.LiveSession.Instance is { } keySender)
        {
            if (keysSentHandler != null) hudModel.Keys.KeysSentToServer -= keysSentHandler;
            hudModel.Keys.KeysSentToServer += keysSentHandler = keySender.SendKeyTableSaveAll;
        }
        if (Settings.ReadPhotoModeKeys(out int pmPrimary, out int pmSecondary))
            hudModel.Keys.SetPhotoModeKeys(pmPrimary, pmSecondary);
        hudModel.Keys.LocalKeysSaved += Settings.SavePhotoModeKeys;
        hudModel.Keys.ApplyInScene(hudModel.ServerKeys, PadDefaultsKind(), ScenePadKind());
        SettingsBackupHost.ConsumePendingKeybinds(hudModel.Keys);
        // the own skill system's skill sets live with the session's own pc (a mount's set outlasts a HUD rebuild)
        if (Ms2Godot.Net.LiveSession.Instance is { } setOwner) (hudModel.SkillSets, hudModel.SurvivalSkins) = (setOwner.OwnSkillSets, setOwner.OwnSkins);
        var p = hudModel.Player;
        p.Name = data.Player.Name; p.Level = data.Player.Level;
        SeedWallet(p);
        // jobCode is the sub job (uimainplayerinfo.cpp:1405): 100 Knight, 200 Berserker ... 1100 Soul Binder; the stub
        // numbers its jobs 1, 10, 20 ... 100
        p.SubJob = data.Player.Job <= 1 ? 100 : (data.Player.Job / 10 + 1) * 100;
        p.JobGroup = Ms2.Ui.PlayerState.JobGroupOfSubJob(p.SubJob);
        p.Gender = data.Player.Gender;
        p.HpCur = data.Player.HpCurrent; p.HpMax = data.Player.HpMax;
        p.Channel = (int)data.Player.Channel;    // the user block's channel (a party slot's "Ch. N" line reads its member's)
        p.SpCur = data.SpCurrent; p.SpMax = data.SpMax;
        p.EpCur = data.EpCurrent; p.EpMax = data.EpMax;
        p.Exp = (long)Math.Round(hudModel.NextLevelExp * data.ExpPercent / 100);
        p.AdventureLevel = data.Player.PrestigeLevel;      // the user block's m_530 (vfunc_141); live, WatchLivePlayer's
        // the session's adventure data (the client's globals), so a relayout or a field move keeps it
        if (Ms2Godot.Net.LiveSession.Instance is { } liveAdventure) { p.Adventure = liveAdventure.Adventure; p.Lapenshards = liveAdventure.Lapenshards; }
        if (quickSlotPlayer != null)
        {
            p.SubJob = quickSlotPlayer[0];
            p.JobGroup = Ms2.Ui.PlayerState.JobGroupOfSubJob(p.SubJob);
            if (quickSlotPlayer.Length > 1) p.Level = quickSlotPlayer[1];
        }
        // GetItemUsableState for the slots' lock / disable marks (FUN_1409c3860 flag 4) and the shop's usable filter
        var session = Ms2Godot.Net.LiveSession.Instance;
        itemUse = new Ms2.Ui.Items.ItemUse
        {
            Player = p,
            ServerTime = () => session?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            // SkillSystem::IsEmotionLearned of the own skill system (offline: none learned)
            EmotionLearned = session == null ? null
                : (id, level) => session.Emotions.IsLearned(id, (ushort)level, session.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        };
        // the PC bang, VIP and wedding requirements (inventory.cpp:1590) read the own player's states (offline: none)
        if (session != null) itemUse.FeedPlayerStates(() => session.Me.User?.PcBangGrade ?? 0, () => session.Me.PremiumTime, () => session.Wedding.IsInProgress);
        var slotSources = hudModel.ItemSlotSources ??= new();
        slotSources.UsableState = itemUse.UsableState;
        slotSources.SkillCooldown = BagItemCooldown;
        slotSources.GemstoneLevel = hudModel.Tables.GemstoneUpgrades.Level;         // FUN_140626f20 (itemsocketsystemutil.cpp:205)
        hudModel.LapenshardSkillLevel = OwnLapenshardSkillLevel;
        slotSources.LapenshardLevel = hudModel.Tables.Lapenshards.Level;            // CItemLapenshardTable::GetLevel (itemlapensharddata.cpp:356)
        slotSources.SummonUid = () => session?.Pets.SummonUid ?? 0;                 // the summoned pet's mark (asitemslot.cpp:1322)
        slotSources.QuestMark = ItemQuestMark;                                      // CQuestManager::FUN_1416ce6a0 (questmanager_2.cpp:1280)
        // PC::GetEquipByUid over the worn layers (offline: none worn)
        slotSources.Wears = session == null ? null : uid => session.Me is { } me && (WornHas(me.Equips, uid) || WornHas(me.Outfit2, uid) || WornHas(me.Gems, uid));
        WatchLivePlayer(hudModel);
    }

    /// <summary>Unk_Inventory::GetItemUseError for the HUD's player (<see cref="HudModel"/>).</summary>
    Ms2.Ui.Items.ItemUse itemUse;

    PlayerNameTag playerNameTag;
    int ownTagTitle;     // the title the own tag's name line shows
    /// <summary>The own tag's guild line as shown ("" without one; null before the tag). The live check's view.</summary>
    public string OwnTagGuildScripted => playerNameTag?.ShownGuild;
    Action unwatchLivePlayer;

    /// <summary>UserEnv mode 0 (scenestategame.cpp:4424-4433): UIRewardNotify::FUN_141ac0ac0 @0x141ac0ac0
    /// (uirewardnotify.cpp:483), the title toast with the title's name (FUN_141b720b0).</summary>
    void OnTitleAdded(int id)
    {
        EnsureRewardNotify().ShowTitle(hudModel.Tables.TitleName(id));
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: title toast {id} '{hudModel.Tables.TitleName(id)}'");
    }

    /// <summary>scenestategame.cpp:2445: an EP ball pickup's MyPC::vfunc_88()->SetEp.</summary>
    void OnOwnEpBall(long ep, long max)
    {
        epGauge?.SetEp(ep, max);
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"live: ep gauge SetEp {ep}/{max} at {Time.GetTicksMsec()}: {(epGauge?.Controller is { } c ? $"calls {c.SetEpCalls}, active {c.Active}" : "no gauge")}");
    }

    /// <summary>A worn list holds the uid (CEquipment::FindItemByUid's per-layer search).</summary>
    static bool WornHas(System.Collections.Generic.IReadOnlyList<Ms2.Net.Packets.EquipItem> list, long uid)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++) if (list[i].Uid == uid) return true;
        return false;
    }

    /// <summary>
    /// Live, the HUD player is the session's own character (<see cref="Ms2.Ui.PlayerStateLive"/>: the own FieldAddUser, Stat,
    /// ServerEnter / ExpUp and LevelUp, each field from the client's handler), the chosen character list entry before the own
    /// FieldAddUser; each change sends its status event, and the name tag, the own HP bar and the low-HP effect follow
    /// (OnAddUser's SetName, OnStat's PCBase::vfunc_74). Offline the fixture stays.
    /// </summary>
    void WatchLivePlayer(Ms2.Ui.UiModel model)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void Sync()
        {
            var changed = model.Player.Apply(live.Me, Ms2Godot.Flow.Session.Chosen?.User);
            foreach (var e in changed) model.Notify(e);
            if (model != hudModel) return;
            // the party manager's own-member update follows the listeners (NotifyStatusChanged, uistatuseventlistener.cpp:257)
            if (partyBook != null)
                foreach (var e in changed) Ms2.Ui.Hud.PartyOwnStatus.Apply(partyBook, live.CharacterId, model.Player, e);
            OwnMinimapPicture(live);
            // the own title (UserEnv mode 1, PC::FUN_141661c70's FUN_141a60f00) refreshes the tag's name line too
            if (changed.Contains(Ms2.Ui.StatusEvent.Name) || live.Me.Title != ownTagTitle)
            {
                ownTagTitle = live.Me.Title;
                playerNameTag?.SetName(OwnTagName());
            }
            playerNameTag?.SetGuild(live.Me.GuildName);   // PC::vfunc_129's tag refresh (the own FieldAddUser, the guild packets)
            if (live.Me.User is { } me)
            {
                // UINameTag::Entity::FUN_141a5ff60 (uinametag.cpp:518-526): only scan worn equips for a Condition.Enchant insignia
                var symbols = hudModel.Tables.NametagSymbols;
                var bestEnchant = symbols.BestEnchantFor(live.Me.Insignia, live.Me.Equips, Ms2Godot.Net.LiveSession.IsShownGameItem);
                playerNameTag?.SetSymbol(live.Me.Insignia, live.Me.InsigniaShown, me.Level, me.PrestigeLevel,
                    NameTagSymbolLine.FieldOrTeam(live.FieldProperties.UserTagSymbol, live.Me.Team, live.Me.PvpPoint, live.Me.PvpMode),
                    live.Me.ProxyTrophySum(live.Me.ObjectId), bestEnchant);
            }
            if (changed.Contains(Ms2.Ui.StatusEvent.Hp))
                damageEffect?.Hp(model.Player.HpCur, model.Player.HpMax, live.Me.Dead);
            playerBar?.Died(live.Me.Dead);
        }
        Sync();
        if (model == hudModel)
        {
            void SyncNameTagSkin() => playerNameTag?.SetSkin(live.OwnNameTagSkin);
            SyncNameTagSkin();
            live.OwnNameTagSkinChanged += SyncNameTagSkin;
            unwatchLivePlayer += () => live.OwnNameTagSkinChanged -= SyncNameTagSkin;
        }
        live.Me.Changed += Sync;
        unwatchLivePlayer += () => live.Me.Changed -= Sync;
        live.FieldProperties.UserTagSymbolApplied += Sync;   // field property 5 refreshes the own tag too (FUN_141bcabf0)
        unwatchLivePlayer += () => live.FieldProperties.UserTagSymbolApplied -= Sync;
        if (model != hudModel) return;
        live.TitleAdded += OnTitleAdded;
        unwatchLivePlayer += () => live.TitleAdded -= OnTitleAdded;
        SetOwnRide(model, live.OwnRidee);               // the own pc's ride as the HUD loads (MyPC::IsRiding)
        // one subscription per HUD (BuildHud makes its model once): MyPC::vfunc_120 / vfunc_121 send the riding status event
        // once per ride (mypc.cpp:3317, :3365); a second event while riding would unload the mount portrait's render target
        // and, the slot mode unchanged, not load it again (uimainplayerinfo.cpp:804-835)
        live.OwnRideChanged += OnOwnRide;
        unwatchLivePlayer += () => live.OwnRideChanged -= OnOwnRide;
        live.OwnEpBallPicked += OnOwnEpBall;            // scenestategame.cpp:2445: MyPC::vfunc_88()->SetEp
        unwatchLivePlayer += () => live.OwnEpBallPicked -= OnOwnEpBall;
        // Own head HP bar (UIHpBar::Entity via MyPC::vfunc_80, mypc.cpp:1271-1278): hurt spawn (PC::vfunc_10), battle stance
        // change (PC::vfunc_66 -> UpdateHpBar), every own Stat packet (OnStat -> PCBase::vfunc_74), dead/revive, and PvP point.
        void OnOwnPcSpawn()
        {
            long cur = live.Me.Stats0[Ms2.Net.Packets.PlayerStat.Health] > 0 ? live.Me.Stats2[Ms2.Net.Packets.PlayerStat.Health] : live.Me.User?.HpCurrent ?? 0;
            long max = live.Me.Stats0[Ms2.Net.Packets.PlayerStat.Health] > 0 ? live.Me.Stats0[Ms2.Net.Packets.PlayerStat.Health] : live.Me.User?.HpMax ?? 0;
            playerBar?.Spawn(cur, max, live.SelfInBattle, live.Me.Dead);
            OwnBattle(live.SelfInBattle);
        }
        // the main bar shows it; before the bar is made the model keeps it for the bar's init
        void OwnBattle(bool on)
        {
            if (playerInfo != null) playerInfo.SetBattle(on);
            else model.Player.Battle = on;
        }
        void OnOwnStat(long cur, long max) => playerBar?.Stat(cur, max);
        void OnOwnBattleStance(int objectId, int emotion)
        {
            if (objectId != live.SelfObjectId) return;
            playerBar?.Stance(emotion != 0);
            OwnBattle(emotion != 0);
        }
        void OnOwnDamaged() => playerInfo?.PlayHit();
        if (playerBar != null)
        {
            playerBar.HasPvpPoint = () => live.OwnPvp.HasPoint;
            playerBar.SurvivalKind = () => live.GlobalSurvivalKind;
        }
        if (playerNameTag != null)
            playerNameTag.SurvivalSquad = () => live.GlobalSurvivalKind is var kind and not 0
                ? Ms2.Ui.Skills.SurvivalFieldRules.SquadMate(kind, live.Party is { PartyId: not 0 }) : null;
        if (live.SelfObjectId >= 0) OnOwnPcSpawn();
        live.OwnPcCreated += OnOwnPcSpawn;
        live.OwnStatReceived += OnOwnStat;
        live.BattleStanceChanged += OnOwnBattleStance;
        live.OwnDamaged += OnOwnDamaged;
        unwatchLivePlayer += () =>
        {
            live.OwnPcCreated -= OnOwnPcSpawn;
            live.OwnStatReceived -= OnOwnStat;
            live.BattleStanceChanged -= OnOwnBattleStance;
            live.OwnDamaged -= OnOwnDamaged;
            if (playerBar != null) { playerBar.HasPvpPoint = null; playerBar.SurvivalKind = null; }
            if (playerNameTag != null) playerNameTag.SurvivalSquad = null;
        };
    }

    /// <summary>
    /// The minimap's own circle (createPlayer's imgpath, FUN_141028be0(id, picture, 1)) once the own PC is known: the
    /// first field's minimap is built before the own FieldAddUser brings the user block's picture, so it starts with the
    /// default image and gets the picture by changePlayer here (a picture not downloaded yet follows from
    /// <see cref="ProfileImageReady"/>).
    /// </summary>
    void OwnMinimapPicture(Ms2Godot.Net.LiveSession live)
    {
        if (minimapSide == null || live.Me.User == null) return;
        var path = Ms2Godot.Net.ProfileImageService.Images.Path(live.CharacterId, live.Me.User.Picture ?? "", true);
        if (path != minimapSide.PlayerImage) minimapSide.OnProfileImage(live.CharacterId, path);
    }

    /// <summary>The HUD player's level: the live character's (<see cref="WatchLivePlayer"/>) or the fixture's.</summary>
    int PlayerLevel => Ms2Godot.Net.LiveSession.Active && hudModel != null ? hudModel.Player.Level : data.Player.Level;

    /// <summary>
    /// UIMainPlayerInfo (uimainplayerinfo), UIExpBar (uiexpbar) and UIAdventureLevelExpBar (uiadventurelevelexpbar), each run from its own movie with its C++ side as the
    /// controller (Ms2.Ui.Hud). The model is the HUD's numbers (<see cref="StubHudData"/>); feature 0xbd (the
    /// adventure level bar) is on in the Live feature table.
    /// </summary>
    void PlayerInfo(Control ui)
    {
        var p = hudModel.Player;
        playerInfo = new Ms2.Ui.Hud.MainPlayerInfoController
        {
            StreamerMode = static () => Settings.StreamerMode,
            CursorOverUi = () => As3View.AnyMouseOverUi(GetViewport()),   // FUN_1422aeed0(2): a quick slot dropped on the world is emptied
            SlotWorld = RefreshSlotWorld,
            OnSurvivalField = OnGlobalSurvivalField,
            QuestRewarded = static id => Ms2Godot.Net.LiveSession.Instance?.Quests.Get(id)?.State == 2,
            InField = static () => Ms2Godot.Net.LiveSession.Instance is not { SelfObjectId: < 0 },
            SlotExpand = GameOptions.GamePad.Use,
            PadKind = () => Ms2.Ui.PadPrompts.Effective(Settings.PadPromptStyle, optionHost?.GetPadKind() ?? 0, Ms2Godot.Movement.PadPoll.Model),
            ShowSkillName = () => GameOptions.GamePad.ShowSkillName,
            TooltipPlayer = () => { QuickSlotWorld(); return SkillTooltipPlayer(slotJobs); },
            Send = packet =>
            {
                if (packet is Ms2.Net.Packets.KeyTableUnlockRequest) keyTableUnlocks++;
                if (Ms2Godot.Net.LiveSession.Instance is { } s) s.SendKeyTable(packet);
                else GD.Print($"quick slot: offline, not sent: {packet}");
            },
            Notice = id => SystemNoticeText(hudModel.Tables.Common(id)),
            NoticeBox = id => MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(id), 0, null, ""),
            NoticeText = key => SystemNoticeText(hudModel.Tables.Common(key)),
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            PressKey = ClickedSlotKey,
            UseSkill = ClickedSlotSkill,
            UseUgcOxSlotItem = data => ExecuteUgcOxSlotItem(data),
            TickMs = () => (uint)Time.GetTicksMsec(),
            RideOffRequested = static () => Ms2Godot.Net.LiveSession.Instance?.SendRideOffFromUi(),
        };
        playerInfo.SetExpiringPulse(Settings.BuffExpiringPulse);
        playerInfo.SkillSetModeChanged += mode =>
        {
            upperHudSide?.OnSkillSetMode(mode);   // NotifySkillSetMode's other listener
            cooldownFeedbackTracker?.OnQuickSlotsChanged();
        };
        playerInfo.QuickSlotPageChanged += _ => cooldownFeedbackTracker?.OnQuickSlotsChanged();
        PadInput.Shared.ModifiedKeySelect -= PadModifiedKeySelect;
        PadInput.Shared.ModifiedKeySelect += PadModifiedKeySelect;   // MS2InputService::WasKeyPressedGated's UIMainPlayerInfo::ShowModifiedKeySelect
        OwnBuffs();
        playerInfo.AvatarRideeChanged += FreeRideeAvatar;
        playerInfoMovie = NewMainBar();
        ShowBuffs();
        SyncOwnCustomBuffs();
        RideeAvatarLookup(playerInfoMovie);
        ui.AddChild(playerInfoMovie);
        EnsureQuickSlotFeedback();
        WatchQuickSlotState();
        Callable.From(OpenAskedKeySettingSelect).CallDeferred();     // a mode 9 from before the HUD
        WireClosetTabs();
        expBarModel = hudModel;
        expBarSide = new Ms2.Ui.Hud.ExpBarController { ShowPoint = GameOptions.Current.StatusOption.DisplayExpValue };
        expBarSide.BarClicked += ToggleLevelUpGuide;      // vfunc_28 OnClickBar (uiexpbar.cpp:244): ToggleDialog(0x4efa)
        ui.AddChild(expBarMovie = NewExpBar(false));
        if (Ms2Godot.Net.LiveSession.Instance == null)      // live, the Prestige packets fill it (WatchPrestige)
            p.AdventureExp = (long)Math.Round(hudModel.Tables.AdventureLevelLvUpExp * data.AdventureExpPercent / 100);
        adventureBar = new Ms2.Ui.Hud.AdventureLevelExpBarController { ShowPoint = GameOptions.Current.StatusOption.DisplayExpValue };
        // vfunc_28 OnClickBar: ToggleDialog(0x4f67) with feature 0xfb, else the older 0x4f87
        adventureBar.BarClicked += () =>
        {
            ToggleAdventureLevel();
        };
        ui.AddChild(adventureBarMovie = NewExpBar(true));
    }

    /// <summary>Defers <see cref="QuickSlotFeedbackOverlay"/> and <see cref="Ms2.Ui.Skills.CooldownFeedbackTracker"/>
    /// creation until at least one opt-in quickslot feedback option is enabled.</summary>
    void EnsureQuickSlotFeedback()
    {
        if (quickSlotFeedbackOverlay != null || playerInfo == null || playerInfoMovie == null) return;
        if (!Settings.QuickslotUnusableCues && Settings.CooldownReadyAlertSeconds <= 0 && !Settings.InactiveBarCooldowns)
            return;
        CreateQuickSlotFeedback();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void CreateQuickSlotFeedback()
    {
        cooldownFeedbackTracker = new Ms2.Ui.Skills.CooldownFeedbackTracker(
            id => hudModel.Tables.Skills.GetSkillData(id),
            id => EnsureSlotJobs()?.LevelData(id)?.Cooldown,
            id => hudModel.Tables.SkillName(id),
            () => Ms2Godot.Net.LiveSession.Instance?.Cooltimes,
            () => hudModel.ServerKeys,
            () => unchecked((uint)Ms2Godot.Net.LiveSession.CastTick()),
            () => unchecked((uint)Time.GetTicksMsec()),
            key => FieldAudio.Instance?.PlayUi(key))
        {
            ReadyThresholdSeconds = Settings.CooldownReadyAlertSeconds,
            InactiveBarEnabled = Settings.InactiveBarCooldowns,
        };
        if (cooltimesWired != null)
        {
            cooltimesWired.Started += cooldownFeedbackTracker.OnCooldownStarted;
            cooltimesWired.Ended += cooldownFeedbackTracker.OnCooldownEnded;
            cooldownFeedbackTracker.OnQuickSlotsChanged();
        }
        NewQuickSlotOverlay();
    }

    void NewQuickSlotOverlay()
    {
        quickSlotFeedbackOverlay = new QuickSlotFeedbackOverlay(playerInfo, playerInfoMovie, cooldownFeedbackTracker, assets);
        playerInfoMovie.AddChild(quickSlotFeedbackOverlay);
    }

    RideeAvatarView rideeAvatar;

    void FreeRideeAvatar(RideeRow row)
    {
        if (rideeAvatar != null && rideeAvatar.Row != row) { rideeAvatar.QueueFree(); rideeAvatar = null; }
    }

    /// <summary>
    /// The main player info's mount portrait: its RideeInfo clip loads "img://&lt;movie&gt;:faceView/100/100" (loadRenderTarget,
    /// <see cref="Ms2.Ui.Hud.MainPlayerInfoController.LoadRenderTarget"/>), which UIMainPlayerInfo::vfunc_25 (@0x1419efa60,
    /// uimainplayerinfo.cpp:663-678) fills with the model view of the controller's UIAvatarRidee: here a
    /// <see cref="RideeAvatarView"/> of <see cref="Ms2.Ui.Hud.MainPlayerInfoController.AvatarRidee"/>, built on the first load
    /// and freed when the ridee changes (vfunc_oa0_20 deletes m_ridee before it builds the next).
    /// </summary>
    void RideeAvatarLookup(MovieDialog movie)
    {
        string face = "img://" + movie.Host.Id + ":" + RideeAvatar.ImageName + "/";
        if (movie.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(face, StringComparison.OrdinalIgnoreCase) || playerInfo.AvatarRidee is not { } row) return null;
                if (rideeAvatar == null && RideeAvatarView.SizeOf(url) is { } size
                    && (rideeAvatar = RideeAvatarView.Create(assets.Packs, Settings.NifXml, row, size)) != null)
                {
                    AddChild(rideeAvatar);
                    if (Ms2Godot.Net.LiveSession.LiveCheck)
                        GD.Print($"ridee avatar: {row.Id} {size.X}x{size.Y} eye {rideeAvatar.CameraAt.Eye} at {rideeAvatar.CameraAt.Target}");
                }
                return rideeAvatar?.Image;
            };
    }

    // ---- game menu ---------------------------------------------------------------------------------------------------

    MovieDialog gameMenuMovie;
    static Ms2.Ui.Hud.GameMenuTable gameMenuTable;    // CGameMenuTable, read once

    /// <summary>The game menu's table, read at its first use; names in the data that are no entry here go to the log then.</summary>
    Ms2.Ui.Hud.GameMenuTable LoadGameMenuTable()
    {
        if (gameMenuTable != null) return gameMenuTable;
        gameMenuTable = Ms2.Ui.Hud.GameMenuTable.Load(assets.Packs, hudModel.IsFeatureEnabled);
        if (gameMenuTable.UnknownNames.Count > 0) GD.Print("game menu: entries of the data not known here, left out: " + string.Join(", ", gameMenuTable.UnknownNames));
        return gameMenuTable;
    }

    /// <summary>The game scene's HUD set opens with a local player (<see cref="Ms2.Ui.Hud.GameSceneHudOpen"/>): live, the field
    /// scene loads before the own FieldAddUser, whose MyPC opens it; offline the fixture is the player.</summary>
    Ms2.Ui.Hud.GameSceneHudOpen hudOpen;

    Ms2.Ui.Hud.GameSceneHudOpen HudOpen()
    {
        if (hudOpen != null) return hudOpen;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return hudOpen = new(true);
        var open = hudOpen = new(live.SelfObjectId >= 0);
        if (!open.HasLocalPlayer)
        {
            live.OwnPcCreated += open.OnLocalPlayerCreated;
            TreeExiting += () => live.OwnPcCreated -= open.OnLocalPlayerCreated;
        }
        return open;
    }

    /// <summary>
    /// The game menu: the live counts' watchers at the HUD's load, and UIGameMenuDialog (0x4e28, CUIService::FUN_141ad9e50,
    /// uiservice.cpp:738) when the set opens, so its first RefreshMenu (OnLoadComplete, uigamemenudialog.cpp:855) asks its
    /// entries' m_isEnabled (the jobchange entry's CanChangeJob) of the local player. Until then the slot keeps its place
    /// among the HUD's movies.
    /// </summary>
    void GameMenu(Control ui)
    {
        WatchAchieves();
        WatchAdPush();
        WatchMails();
        WatchTrades();
        WatchStorage();
        WatchBirthday();
        WatchMinigames();
        WatchItemBillboard();
        WatchInstrument();
        WatchAllianceQuest();
        WatchEnchantScroll();
        WatchBlackMarket();
        WatchShop();
        WatchBeauty();
        WatchFittingDoll();
        WatchTriggerEditor();
        WatchBuddies();
        WatchGuild();
        WatchChangeJob();
        WatchQuestPostBox();
        WatchGameMenuPopups();
        WatchAttend();
        WatchItemEventBox();
        WatchQuestEvents();
        WatchQuestDispatch();
        WatchVip();
        var slot = new Control { Name = "GameMenuSlot", MouseFilter = Control.MouseFilterEnum.Ignore };
        ui.AddChild(slot);
        HudOpen().Open(() =>
        {
            if (!IsInstanceValid(slot)) return;
            OpenGameMenu(slot);
            slot.QueueFree();
        });
    }

    readonly RayQuery bagFloorRay = RayQuery.CastRay(Movement.MoveConfig.DownRayGroups);

    /// <summary>InvenSlot::vfunc_26's last check (invenslot.cpp:1491-1502): CPhysXHelper::CastRay from the player's point
    /// (PCBase::FUN_1416767d0, the ridee's when riding) straight down on groups 0x389 with no length limit. True without a player's
    /// body: the server decides.</summary>
    bool FloorBelowPlayer()
    {
        if (OwnPlayer() is not { } p || !p.IsInsideTree()) return true;
        var at = p.Mount?.Visual is { } ridee && IsInstanceValid(ridee) ? ridee.GlobalPosition : p.GlobalPosition;
        return bagFloorRay.NearestDown(p.GetWorld3D().DirectSpaceState, at, 0f, p.GetRid(), Movement.MoveConfig.DownRayGroups) != null;
    }

    static bool? MenuButtonLabelsOption() => Settings.MenuButtonLabels;

    /// <summary>What the loaded data set shows under the game menu's buttons: feature 0xc4 MainMenuText (KMS on, GMS2 off).</summary>
    bool MenuButtonLabelsDataDefault() => ExperimentalOptions.MenuButtonLabelsShownBy(assets.Packs);

    /// <summary>"Show button labels" changed (saved, or a settings import): the game menu rebuilds its entries, so its top
    /// entries' captions follow at once (RefreshMenu: clearMenu, the entries, FitTags).</summary>
    void ApplyMenuButtonLabels() => gameMenu?.RefreshMenu();

    /// <summary>
    /// UIGameMenuDialog: its movie (uigamemenudialog) with its C++ side (GameMenuController), put in its layer (0xe) of the slot's parent. The movie
    /// loads the face portrait as "img://&lt;movie&gt;:faceView/92/106" (loadRenderTarget), which vfunc_25 fills with
    /// CreatePortrait(92, 106): the portrait view's image here.
    /// </summary>
    void OpenGameMenu(Control slot)
    {
        LoadGameMenuTable();
        var c = gameMenu = new Ms2.Ui.Hud.GameMenuController
        {
            Table = gameMenuTable, NotifyCount = CommunityNotifyCount, EnabledBy = GameMenuEnabledBy, NewBy = GameMenuNewBy, FilterPasses = GameMenuFilterPasses, ChangeJobStartQuest = ChangeJobStartQuest,
            HomeNotifyCount = HomeNotifyCount,
            StatPointsLeft = () => Ms2Godot.Net.LiveSession.Instance?.Me?.StatPoints.Remaining ?? 0,
            CanUpgradeAnySkill = CanUpgradeAnySkill,
            AdventureBarCount = () => Ms2Godot.Net.LiveSession.Instance?.AdventurerBarCount ?? 0,
            SkyFortressEnabled = SkyFortressMenuEnabled,
            PostboxQuests = PostboxQuests, QuestType = PostboxQuestType,
            MenuTexts = GameMenuPopupTexts,
        };
        // Live, the menu opens at the own MyPC (GameSceneHudOpen), after CharacterAbility() ran at the HUD build: it takes the
        // ability state here, so its first RefreshMenu raises the characterability up mark (FUN_141938850,
        // uigamemenudialog.cpp:1278-1300) as the client's does. Offline the menu is built first and SetCharacterAbility gives it.
        if (characterAbility is { } ability)
        {
            c.AbilityTable = ability.Table;
            c.Abilities = ability.Data;
            c.IsQuestRewarded = ability.IsQuestRewarded;
        }
        c.SetNotifyRedCircle7Flag(agreementReminder);
        c.ToggleDialog += GameMenuToggle;
        c.HomeReturnShown = () => Ms2Godot.Net.LiveSession.Instance?.HomeReturnShown(id => HomeOptionHost.FieldIsHome(assets.Packs, id)) ?? true;
        c.OwnPetInfo = () => Ms2Godot.Net.LiveSession.Instance?.OwnPetMenuInfo();   // uigamemenudialog.cpp:1513-1518
        c.TogglePetAuto = () => Ms2Godot.Net.LiveSession.Instance?.TogglePetAuto() ?? 0;   // OnPetAttack: SendRequestPet
        c.MenuAction += GameMenuAction;
        c.SelectTrigger = id => Ms2.Ui.Guide.GuideManager.Current?.AddTrigger(Ms2.Ui.Guide.GuideTrigger.SelectGameMenu, id, 0);
        c.Button += GameMenuButton;   // OnContract (uigamemenudialog.cpp:2170-2183)
        Settings.MenuButtonLabelsChanged -= ApplyMenuButtonLabels;
        Settings.MenuButtonLabelsChanged += ApplyMenuButtonLabels;
        if (portrait == null && (portrait = PortraitView.Create(assets.Packs, Settings.NifXml)) != null) AddChild(portrait);
        // AddChild, not slot.AddSibling: add_sibling moves the node after it is parented, undoing the layer insert (DialogLayerOrder.Added).
        slot.GetParent().AddChild(gameMenuMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow())));
        string face = "img://" + gameMenuMovie.Host.Id + ":faceView/";
        if (gameMenuMovie.View is { } v) v.ImageLookup = url => url.StartsWith(face, StringComparison.OrdinalIgnoreCase) ? portrait?.Image : null;
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"game menu: opened, jobchange {(c.Listed.Contains(54) ? "listed" : "not listed")}");
    }

    /// <summary>A game menu entry's m_onClick (the game menu and the highlight menu run the same one).</summary>
    void GameMenuAction(Ms2.Ui.Hud.GameMenuDef def)
    {
        if (def.Action == GameMenuActions.OpenLearningQuest) OpenLearningQuest();
        else if (def.Action == GameMenuActions.ToggleSystemShop) ToggleShopTab(9);   // uigamemenudialog.cpp:2209
        else if (def.Action == GameMenuActions.ToggleChangeJob) ToggleChangeJob();   // FUN_14193d590, uigamemenudialog.cpp:2200
        else if (def.Action == GameMenuActions.ToggleFamePointBoard) FamePointBoardMenu();   // FUN_14193cea0, uigamemenudialog.cpp:2101
        else if (def.Action == GameMenuActions.ToggleDungeonSearch) ToggleDungeonSearch();   // FUN_14193d5e0, uigamemenudialog.cpp:2213
        else if (def.Action == GameMenuActions.ToggleArena) ToggleArenaEntry();   // FUN_14193b670, uigamemenudialog.cpp:1821
        else if (def.Action == GameMenuActions.ToggleUgcShop) { if (GameMenuBindings.UgcShopMayOpen(Trades)) ToggleMeratMarket(); }   // FUN_14193b630
        else if (def.Action == GameMenuActions.ToggleUgcDesign) ToggleUgcDesign();
        else if (def.Action == GameMenuActions.ToggleCashAttend) ToggleCashAttend();   // FUN_14193d560, entry 53 (ToggleDialog 0x4eb9)
        else if (def.Action == GameMenuActions.OpenLongTermAttendGift) LongTermAttendMenu();   // @0x14193c660, entry 64
        else if (def.Action == GameMenuActions.ToggleAttend) ToggleAttendGift();   // FUN_14193c630, uigamemenudialog.cpp:1997
        else if (def.Action == GameMenuActions.ToggleMentoring) MentoringMenu();   // FUN_14193c930, uigamemenudialog.cpp:2052
        else if (def.Action == GameMenuActions.TogglePetSystem) { if (hudModel.IsFeatureEnabled(0x8c)) TogglePetSystem(); }   // FUN_14193c730, uigamemenudialog.cpp:2014
        else if (def.Action == GameMenuActions.SelectCharacter) SystemMenuSelectCharacter?.Invoke();   // FUN_14193d3d0: SendRequestQuit, as the system menu's OnSelectCharacter
        else if (def.Action == GameMenuActions.LevelUpPackage) LevelUpPackageMenu();   // FUN_14193c3c0, uigamemenudialog.cpp:1970
        else if (def.Action == GameMenuActions.GameEnd) ShowGameExitBox(commonStrings);   // FUN_14193d400: box 0x288, type 0x17 (uigamemenudialog.cpp:2164)
        else if (def.Action == GameMenuActions.TogglePayback) PaybackMenu();   // FUN_14193d700, uigamemenudialog.cpp:2238
        else if (def.Action == GameMenuActions.ToggleTimeRun) TimeRunMenu();   // FUN_14193c800 @0x14193c800, uigamemenudialog.cpp:2005
        else if (def.Action == GameMenuActions.ToggleRps) RpsMenu();   // FUN_14193d250 @0x14193d250, entry 47
        else if (def.Action == GameMenuActions.ToggleCoupleDance) CoupleDanceMenu();   // FUN_14193d320 @0x14193d320, entry 57
        else if (def.Action == GameMenuActions.ToggleGallery) GalleryMenu();   // FUN_14193cf60 @0x14193cf60, entry 45
        else if (def.Action == GameMenuActions.OpenStampEvent) StampEventMenu();   // OpenStampEventDialog @0x14193c550, uigamemenudialog.cpp:1986
        else if (def.Action == GameMenuActions.WorldChampion) WorldChampionMode8();   // SendWorldChampionMode8 @0x14193d520, uigamemenudialog.cpp:2186
        else if (def.Action == GameMenuActions.ToggleVip) { if (hudModel.IsFeatureEnabled(VipDialogController.FeatureId)) ToggleVip(); }   // FUN_14193bda0, uigamemenudialog.cpp:1902
        else if (def.Action == GameMenuActions.ToggleCashShop) ToggleCashShop();   // FUN_14193b5b0, uigamemenudialog.cpp:1805
        else if (def.Action == GameMenuActions.ReturnHome) HomeReturnMenu();   // FUN_14193b750, uigamemenudialog.cpp:1830
        else if (def.Action == GameMenuActions.BeautyHair || def.Action == GameMenuActions.BeautySkin || def.Action == GameMenuActions.BeautyItem)
            BeautyGotoMenu(GameMenuGoto.BeautyMapType(def.Action));   // FUN_14193bf70 / bfa0 / bfd0 -> FUN_14193e2e0
        else if (def.Action == GameMenuActions.EpicRestart) EpicRestartMenu();   // FUN_14193c000, uigamemenudialog.cpp:1946
        else if (def.Action == GameMenuActions.ToggleFieldRewards) ToggleFieldRewards();   // an extended server's entry "fieldrewards"
        else if (def.Action == GameMenuActions.SkyFortress) SkyFortressMenu();   // FUN_14193d030, uigamemenudialog.cpp:2100
    }

    /// <summary>CUIService::ToggleDialog for a game menu entry, for the dialogs this HUD has (<see cref="GameMenuBindings.BoundUiIds"/>):
    /// the system menu (0x4e21, as Esc toggles it), the quest log (0x4e3e), the world map (0x4e42) and the others below.</summary>
    void GameMenuToggle(int id)
    {
        minimapSide?.DismissToggledTab();
        if (id == 0x4e21) { if (systemMenu == null || systemMenu.IsClosed) OpenSystemMenu(); else systemMenu.Close(); }
        else if (id == 0x4e3e) ToggleQuestLog();
        else if (id == WebBrowserDialogController.UiId) ToggleWebBrowser();    // entries 14 / 36 "maver", key row 400015
        else if (id == 0x4e42) ToggleWorldMap();
        else if (id == 0x4e2d) ToggleInventory();
        else if (id == 0x4e97) ToggleBlackMarket();     // entry 18 "blackmarket", key row 400021
        else if (id == FieldShortcuts.PvpArena) ToggleRankDuel();     // key row 400020 (its feature is tested by DialogOfAction)
        else if (id == 0x2711) ToggleMyInfo();      // "characterinfo" (gameeventmanagercli.cpp:486-494)
        else if (id == 0x4efa) ToggleLevelUpGuide();
        else if (id == 0x4f2f) ToggleLevelUpPackage();
        else if (id == 0x4f0b) ToggleGameDictionary();
        else if (id == 0x4e49) ToggleMail();
        else if (id == 0x4e4d) ToggleCommunity();
        else if (id == GuildDialogController.UiId) ToggleGuild();
        else if (id == ClubDialogController.UiId) ToggleClub();
        else if (id == PartySearchDialogController.UiId) TogglePartySearch();   // entry 25 "partysearch"
        else if (id == 0x4e73) ToggleAchieve();
        else if (id == 0x4f2d) ToggleSkillBook();
        else if (id == 0x4ef6) ToggleSkillCompact();    // entry 27 "compactkey" (gameeventmanagercli.cpp:692)
        else if (id == 0x4f67 || id == 0x4f87) ToggleAdventureLevel();
        else if (id == Ms2.Ui.Hud.LapenshardSystemController.UiId) ToggleLapenshard();
        else if (id == GameMenuController.CharacterAbilityUiId) ToggleCharacterAbility();
        else if (id == 0x4f1e) ToggleMastery();
        else if (id == 0x4ee6) ToggleFishingBook();     // an extended server's entry "fishingbook"
        else if (id == 0x4e7a) ToggleDynamicAction();   // UIDynamicActionDialog
        else if (id == 0x4f80) ToggleChatEmoticon();    // UIChatEmoticonDialog
        else if (id == BeautyListDialogController.UiId) ToggleBeautyList();   // entry 17 "beauty", key row 400024
        else if (id == ChangeJobDialogController.UiId) ToggleChangeJob();
        else if (id == DailyMissionController.UiId) ToggleDailyMission();
        else if (id == WeddingDialogController.UiId) ToggleWedding();
        else if (id == QuestPostBoxDialogController.UiId) ToggleQuestPostBox();   // the quest button's OnQuest
        else if (id == RpsEventDialogController.UiId) RpsMenu();             // entry 47 "rps"
        else if (id == CoupleDanceEventDialogController.UiId) CoupleDanceMenu();   // entry 57 "coupledance"
        else if (id == GalleryEventDialogController.UiId) GalleryMenu();     // entry 45 "gallery"
        else if (id == CollectItemGroupEventDialogController.UiId) CollectItemGroupMenu();   // entry 60 "collectitemgroupevent"
        else if (id == BingoEventDialogController.UiId) BingoMenu();                         // entry 61 "bingoevent"
        else if (id == TimeRunEventDialogController.UiId) TimeRunMenu();      // entry 41 "timerun"
        else if (id == StampEventDialogController.UiId) StampEventMenu();     // entry 37 "stamp"
        else if (id == CashAttendDialogController.UiId) ToggleCashAttend();    // entry 53 "cashAttend"
        else if (id == LongTermAttendDialogController.UiId) LongTermAttendMenu();   // entry 64 "longtermattendgift"
        else if (id == AttendGiftDialogController.UiId) ToggleAttendGift();    // entry 38 "attend"
        else if (id == ArcadeMainDialogController.UiId) ToggleArcadeMain();   // entry 6 "arcade"
        else if (id == GameRankingDialogController.UiId) ToggleGameRanking();   // entry 29 "ranking"
        else if (id == GamePadMenuController.UiId) ToggleGamePadMenu();   // key row 800004, UIGamePadMenuDialog
        else if (id == PetSystemDialogController.UiId) TogglePetSystem();     // entry 39 "pet", key row 400035
        else if (id == Ms2.Ui.Shop.MeratMarketDialogController.UiId) ToggleMeratMarket();   // entry 15 "ugcshop"
        else if (id == UgcCameraDialogController.DialogId) ToggleUgcCamera();   // key row 400008, the menu's OnCamera
        else if (id == ManufactureStatusController.UiId) ToggleManufactureStatus();   // key row 400019
        else if (id == VipDialogController.UiId) ToggleVip();   // entry 23 "vip", key row 400026
        else if (id == CashShopDialogController.UiId) ToggleCashShop();   // entry 16 "cashshop", key row 400017
        else if (id == MapleSurvivalDialogController.UiId) { if (!MapleSurvivalMenuClosed(MapleSurvivalLobby != null)) ToggleMapleSurvival(); }   // entry 50 "survival"
        else if (id == MapleSurvivalPassDialogController.UiId) { if (!MapleSurvivalMenuClosed(MapleSurvivalPass != null)) ToggleMapleSurvivalPass(); }   // entry 50 with the pass mode feature 160
        else if (unhandledMenuIds.Add(id))   // a dialog this HUD does not have: said once, no fallback
            GD.Print($"game menu: 0x{id:x} not handled ({(GameMenuBindings.KeyOnlyNotPorted.TryGetValue(id, out var why) ? why : "not listed")})");
    }

    readonly HashSet<int> unhandledMenuIds = new();

    // ---- character window: uimyinfodialog run by its own ActionScript, UIMyInfoDialog's C++ side as MyInfoController --

    MovieDialog myInfoMovie;                    // from open until OnEndClose
    Ms2.Ui.Hud.MyInfoController myInfo;
    Ms2.Formats.Text.BanTextChecker mottoChecker;   // CommonString::GetChecker for the motto box
    Ms2.Net.Packets.MyCharacter offlineMe;
    /// <summary>The offline own character: the HUD fixture's record, wearing what the field shows (the starter look, as the
    /// worn model's items) so the equipment window's icons match the model.</summary>
    Ms2.Net.Packets.UserBlock offlineChosen;
    Ms2.Net.Packets.MyCharacter OfflineMe()
    {
        var chosen = Flow.Session.Chosen?.User;
        if (offlineMe != null && ReferenceEquals(offlineChosen, chosen)
            && (Ms2Godot.Look.PlayerLook.OfflineWorn == null || ReferenceEquals(offlineMe.Equips, Ms2Godot.Look.PlayerLook.OfflineWorn))) return offlineMe;
        var me = offlineMe ?? UiFixture.Character();
        if (Ms2Godot.Look.PlayerLook.OfflineWorn is { } worn)
        {
            me.Equips = worn;
            if (me.User != null) { me.User.Gender = (byte)Ms2Godot.Look.PlayerLook.OfflineGender; me.User.JobCode = Ms2Godot.Look.PlayerLook.OfflineJob; }
        }
        // the chosen list entry's own name, level, job, gender and skin (the fixture's only when no character was chosen)
        Ms2Godot.Look.PlayerLook.TakeChosen(me.User, chosen);
        offlineChosen = chosen;
        return offlineMe = me;
    }

    Action unwatchMyInfo;

    /// <summary>CUIService::ToggleDialog(0x2711): open when closed, else vfunc_67.</summary>
    void ToggleMyInfo()
    {
        if (myInfo == null || myInfo.IsClosed) OpenMyInfo();
        else if (phoneBag is { ShowsCharacter: false }) phoneBag.ShowCharacter();       // the phone's window for both is up, at an item
        else myInfo.Close();
    }

    /// <summary>
    /// Opens the character window over the live session's own character (FieldAddUser, Stat, AttributePoint, UserEnv,
    /// HomeCommand) or, with no live session, a fixture in those packets' shapes (<see cref="UiFixture.Character"/>). Before
    /// the own FieldAddUser there is no record and, as UIMyInfoDialog::vfunc_65 without a local player, nothing opens.
    /// The stat point requests go to the live session (offline nothing is sent); the motto, title and screenshot requests are
    /// only logged.
    /// </summary>
    void OpenMyInfo()
    {
        if (GuideRefusesOpen("MyInfoDialog")) return;
        if (PhoneBagSet() == null) { ShowMyInfo(); return; }
        ShowInventory();                                // the phone's one window for both
        if (myInfo is { IsClosed: false }) phoneBag?.ShowCharacter();
    }

    void DropMyInfo()
    {
        unwatchMyInfo?.Invoke(); unwatchMyInfo = null;
        if (myInfoMovie != null) { myInfoMovie.Host.Unload(); myInfoMovie.QueueFree(); myInfoMovie = null; }
    }

    void ShowMyInfo()
    {
        phoneFigure = null;
        DropMyInfo();
        var live = Ms2Godot.Net.LiveSession.Instance;
        var me = live != null ? live.Me : OfflineMe();
        Func<long> now = () => live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (me.ToPcInfo(now()) == null) { GD.Print("character: the live session has no own character yet"); return; }
        var c = new Ms2.Ui.Hud.MyInfoController
        {
            Record = () => Ms2.Ui.Hud.WeddingManagerState.FillRecord(me.ToPcInfo(now()), live?.Wedding?.Proxy), LocalGems = () => me.Gems, StatPoints = me.StatPoints, ServerTime = now,
            Inventory = live != null ? live.Inventory : OfflineInventory(),
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            SymbolId = () => me.Insignia, GmGrade = () => me.User?.GmGrade ?? 0,
            AchieveTally = () => live?.AchieveSum ?? 0,   // the fixture: an empty trophy book
            Shield = () => ownBuffs?.TotalShieldValue() ?? 0,   // BuildShieldRow: the local player's AdditionalCliList
            SymbolPlayer = () => live?.SymbolPlayer(),
            LocalPlayerDead = () => me.Dead,              // PCBase::IsDead (FieldAddUser, UserState 12 / DeadUser, Revival)
            InBattle = () => live?.SelfInBattle ?? false,
            FieldKnown = () => live?.FieldDataKnown ?? false,
            FieldLimitsStatPoints = () => live?.FieldHasLimitContent(0x10) ?? false,    // uimyinfodialog.cpp:896
            OnSurvivalField = OnGlobalSurvivalField,
            UseOpenAnim = () => live?.MyInfoUseOpenAnim ?? 0,
        };
        if (live != null) c.Send = live.SendAttributePoint;   // the stat points, the motto and the title (MyInfo)
        c.OwnMotto = () => me.User?.Motto ?? "";
        c.CheckMotto = memo => (mottoChecker ??= WindowTables.Checker(assets.Packs, assets.Language))
            .CheckTodayMemo(memo, out var refused) == 0 ? null : refused ?? "";
        c.SystemNotice += SystemNotice;
        c.ItemSound += item => PlayItemSound(item?.Data);
        c.WarningSound = key => FieldAudio.Instance?.PlayUi(key);
        c.ToggleDialog += id =>
        {
            if (id == NametagSymbolSettingController.UiId) ToggleNametagSymbol();
            else if (id == ClosetDialogController.UiId) ToggleCloset();
            else GD.Print($"character: dialog 0x{id:x} is not in this HUD");
        };
        c.OpenDialog += id =>
        {
            if (id == GemSettingDialogController.UiId) OpenGemSetting(c.GemSettingSlot);
            else GD.Print($"character: dialog 0x{id:x} is not in this HUD");
        };
        c.Button += name =>
        {
            if (name == "onchangeprofile") Ugc().OpenProfileUpload();   // UIMyInfoDialog::OnChangeProfile
            else GD.Print($"character: {name} is not sent (display only)");
        };
        // GetProfileImagePath (@0x141336c90): FUN_141028be0(id, picture, 1)
        c.ProfileImagePath = pc => Ms2Godot.Net.ProfileImageService.Images.Path(pc.CharacterId, pc.Picture, true);
        BindBoxAnswers();
        void Changed() => c.MarkChanged((long)Time.GetTicksMsec());
        void OnCodiActivated(long _, long __) => c.OnActiveMyCodiTabNotify();
        void OnCodiActiveChanged(bool _) => c.OnActiveCodiTabChanged();
        c.CodiAvatarRefresh = () => c.MarkDirty((long)Time.GetTicksMsec());
        var unwatchRecord = c.WatchRecord(me, () => (long)Time.GetTicksMsec());   // level / job / stats / equipment
        var unwatchMark = live != null ? c.WatchWedding(live.Wedding, () => (long)Time.GetTicksMsec()) : null;
        if (live != null)
        {
            live.AchievesChanged += Changed; live.OwnMottoChanged += c.TodayMemoChanged;
            live.OwnCodiTabActivated += OnCodiActivated; live.OwnCodiTabActiveChanged += OnCodiActiveChanged;
        }
        // one release for the record and the session handlers: the window's unload, the next open and the scene's teardown
        // (the session outlives the scene) all run it
        Action unwatch = () =>
        {
            unwatchRecord();
            unwatchMark?.Invoke();
            if (live == null) return;
            live.AchievesChanged -= Changed; live.OwnMottoChanged -= c.TodayMemoChanged;
            live.OwnCodiTabActivated -= OnCodiActivated; live.OwnCodiTabActiveChanged -= OnCodiActiveChanged;
        };
        unwatchMyInfo = unwatch;
        AvatarView view = null;
        var m = OpenCharacterMovie(c, (m, url) =>
        {
            if (!url.StartsWith("img://" + m.Host.Id + ":avatar/", StringComparison.OrdinalIgnoreCase) || c.Avatar == null) return null;
            if (view == null && AvatarView.SizeOf(url) is { } size
                && (view = AvatarView.Create(assets.Packs, Settings.NifXml, size, c.Avatar)) != null)
            {
                AddChild(view);
                // the AvatarPC clones the own player's continuous keep effects of its shown items (ClonePC::vfunc_151)
                view.CloneBuffsFrom(() => ownBuffs, id => hudModel.Tables.Items?.Get(id));
            }
            return view?.Image;
        }, m => { if (myInfoMovie == m && IsInsideTree()) OpenMyInfo(); });
        c.Unloaded += () =>
        {
            unwatch();
            if (unwatchMyInfo == unwatch) unwatchMyInfo = null;
            m.Host.Unload();
            m.QueueFree();
            if (myInfoMovie == m) myInfoMovie = null;
        };
        myInfo = c; myInfoMovie = m;
        c.RotateLimit = avatarLimit ??= Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(assets.Packs);
        c.AvatarBuffsDirty += () => view?.MarkBuffsDirty();
        c.Unloaded += () => { view?.QueueFree(); view = null; };
        uiRoot.AddChild(m);
    }

    /// <summary>
    /// CSceneStateGame::OnBuff (@0x141720480, scenestategame.cpp:7600-7672) for MyPC, to the character window (0x2711): an add the
    /// list took, any remove and a modify of a held effect call FUN_141a5a560 (<see cref="MyInfoController.MarkChanged"/>); an add
    /// or a remove of a found effect posts NotifyChangeBuff with that effect (<see cref="MyInfoController.OnBuffChanged"/>).
    /// </summary>
    void OwnBuffToMyInfo(Ms2.Net.Packets.BuffPacket b, Ms2.Ui.Skills.AdditionalBuff before, Ms2.Ui.Skills.AdditionalBuff after)
    {
        if (myInfo == null || myInfo.IsClosed) return;
        long now = (long)Time.GetTicksMsec();
        switch (b.Mode)
        {
            case Ms2.Net.Packets.BuffPacket.Add:
                if (after == null || after == before) return;
                myInfo.MarkChanged(now);
                myInfo.OnBuffChanged(after);
                break;
            case Ms2.Net.Packets.BuffPacket.Remove:
                myInfo.MarkChanged(now);
                myInfo.OnBuffChanged(before);
                break;
            case Ms2.Net.Packets.BuffPacket.Modify:
                if (after != null) myInfo.MarkChanged(now);
                break;
        }
    }

    /// <summary>
    /// UIUGCEventDispatcher::OnProfileImage(character id, key) to the HUD's listeners: the minimap (changePlayer with
    /// GetProfileImagePath(key, 1)), the popup menu (GetProfileImagePath(key, 0)), the friend list (uibuddyeventlistener.cpp:706),
    /// the saved sellers of the Meret Market and the two character windows (the key).
    /// </summary>
    void ProfileImageReady(long characterId, string key)
    {
        var images = Ms2Godot.Net.ProfileImageService.Images;
        minimapSide?.OnProfileImage(characterId, images.ProfileImagePath(key, true));
        popupMenu?.OnProfileImage(characterId, images.ProfileImagePath(key, false));
        community?.OnProfile(characterId, key);
        meratMarket?.OnProfileImage(characterId, images.ProfileImagePath(key, true));
        myInfo?.OnProfileImage(characterId, key);
        pcInfo?.OnProfileImage(characterId, key);
    }

    /// <summary>
    /// UIUGCEventDispatcher::OnItemIcon (CUgcDownloadItemIcon::ProcessResult @0x141870840, ugcmanager_2.cpp:609-643): a UGC
    /// item icon is in. InventorySlotBag::vfunc_ugc_2 (@0x14140f030, invenslot.cpp:2202) refreshes the bag slot of the item
    /// and SkillSlotBag::vfunc_ugc_2 (@0x1417638f0, skillslot.cpp:1624) its quick slot; ours also refreshes the equip slots
    /// of the open character windows. The client names one item per download; here every bag item whose look has this icon.
    /// </summary>
    void UgcItemIconReady(int kind, string iconKey, string moviePath)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live)
            foreach (var it in live.Items.Values)
                if (it.HasUgc && Ms2.Ui.UgcProductIcons.IconOf(it.Ugc) == (kind, iconKey))
                {
                    inventory?.RefreshItemSlot(it.Uid);
                    playerInfo?.RefreshItemSlot(it.Uid);
                }
        myInfo?.RefreshUgcIcon(kind, iconKey);
        pcInfo?.RefreshUgcIcon(kind, iconKey);
    }

    // ---- the UGC uploads: CUgcManager and the image upload dialog (UIUGCImageUploadDialog, 0x4e56) --------------------

    Ms2.Ui.Hud.UgcManager ugc;
    Ms2.Ui.Hud.UgcImageUploadController uploadDialog;   // the dialog's C++ side while its movie is loaded
    MovieDialog uploadDialogMovie;                      // from open until OnEndClose

    /// <summary>
    /// The run's CUgcManager for this HUD: its files under user://ugc/ (<see cref="Ms2Godot.Net.UgcFileService"/>), the
    /// upload dialog as the one dialog it opens, the character window as the profile viewer, the posts through the web
    /// host's urq.aspx and the keys to the game server.
    /// The blocked-action checks (CBlockManager::FindBlockedAction 3 / 5 / 8) read the session's block book; dialog 0x4e70
    /// (the banner upload) is <see cref="OpenBannerDialog"/>.
    /// </summary>
    /// <summary>CBlockManager::FindBlockedAction(2) for a typed line: the block's kind and its FUN_140a2fcd0 span.</summary>
    static (int Kind, string Remaining)? ChatPenalty() =>
        Ms2Godot.Net.LiveSession.Instance?.Blocks is { } b && b.FindBlockedAction(2) is { } r ? (r.Kind, b.SpanText(r)) : null;

    Ms2.Ui.Hud.UgcManager Ugc()
    {
        if (ugc != null) return ugc;
        var m = new Ms2.Ui.Hud.UgcManager(new Ms2Godot.Net.UgcFileService(this), hudModel.Tables)
        {
            Mode = () => Ms2Godot.Net.ProfileImageService.Images.Mode,
            BannerBlinded = uid => GameOptions.Blind.IsBlockedId(2, uid),               // ugcmanager_4.cpp:2319
            // CUgcViewerBanner::vfunc_1 (ugcviewerequip.cpp:540-559)
            BannerPosition = id => Ms2Godot.Net.LiveSession.Instance?.BannerRegistry.Find((uint)id)?.Position,
            OwnPosition = () => Ms2Godot.Net.LiveSession.Instance?.OwnClientPosition,
            // ugcmanager_4.cpp:697 passes FUN_141275260(0x2e6, 1, 0); all other UGC CommonNotice/Notice calls pass (1, 1)
            CommonNotice = id => SystemNoticeText(Ms2.Ui.Hud.MessageBoxData.Common(id), Ms2.Ui.Hud.SystemTextController.Warning, id != 0x2e6),
            Notice = SystemNoticeText,                                                         // ShowSystemNotice(text, 1, 1)
            LackMeratAsk = () => SmartPushNotices.ShowLackMeratAsk(),                         // CUIService::FUN_141add1f0
            Box = (id, listener, tag) => Ms2.Ui.Hud.MessageBoxQueue.ShowCommon(id, 0, listener, tag),   // FUN_140d73bc0(id, 0, ..)
            TextBox = text => Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(text, 0, null, ""),
            DialogOpen = id => id == Ms2.Ui.Hud.UgcManager.UploadDialogId ? uploadDialog is { IsClosed: false }
                : id == Ms2.Ui.Hud.UgcManager.BannerDialogId ? bannerDialog is { IsClosed: false }
                : id == Ms2.Ui.Hud.UgcManager.EquipDialogId ? ugcItemEdit is { IsClosed: false }
                : id == Ms2.Ui.Hud.UgcManager.BlueprintDialogId && blueprintCreate is { IsClosed: false },
            CloseDialog = id =>
            {
                if (id == Ms2.Ui.Hud.UgcManager.UploadDialogId && uploadDialog is { IsClosed: false }) uploadDialog.Close();
                else if (id == Ms2.Ui.Hud.UgcManager.BannerDialogId && bannerDialog is { IsClosed: false }) bannerDialog.Close();
                else if (id == Ms2.Ui.Hud.UgcManager.EquipDialogId && ugcItemEdit is { IsClosed: false }) ugcItemEdit.Close();
                else if (id == Ms2.Ui.Hud.UgcManager.BlueprintDialogId && blueprintCreate is { IsClosed: false }) blueprintCreate.Close();
            },
            ToggleDialog = id =>
            {
                if (id == Ms2.Ui.Hud.UgcManager.UploadDialogId)
                {
                    if (uploadDialog is { IsClosed: false }) uploadDialog.Close();
                    else OpenUploadDialog();
                }
                else if (id == Ms2.Ui.Hud.UgcManager.BannerDialogId)
                {
                    if (bannerDialog is { IsClosed: false }) bannerDialog.Close();
                    else OpenBannerDialog();
                }
            },
            UploadDialog = () => uploadDialog is { IsClosed: false } ? uploadDialog : null,
            BannerDialog = () => bannerDialog is { IsClosed: false } ? bannerDialog : null,
            BlueprintDialog = () => blueprintCreate is { IsClosed: false } ? blueprintCreate : null,
            ItemEditDialog = () => ugcItemEdit is { IsClosed: false } ? ugcItemEdit : null,   // ShowUploadResult's 0x4e69 route (ugcmanager_4.cpp:1313-1318)
            BlueprintFeatureOn = () => Ms2.Ui.LobbyFeatures.IsEnabledByName(assets.Packs, Ms2.Ui.FeatureTable.Names[Ms2.Ui.Hud.UgcManager.BlueprintFeature - 1]),
            MyInfo = () => myInfo is { IsClosed: false } ? myInfo : null,
            HasLocalPlayer = () => true,    // the HUD is the field's, over the own player
            InField = () => true,
            User = () => Ms2Godot.Net.LiveSession.Instance?.UgcUser ?? default,
            ActionBlocked = a => Ms2Godot.Net.LiveSession.Instance?.Blocks.FindBlockedAction(a) != null,
            BlockBox = a => Ms2Godot.Net.LiveSession.Instance?.Blocks.BlockedBox(a),
            BlockSpanLine = a => Ms2Godot.Net.LiveSession.Instance?.Blocks.BlockedSpanLine(a),
            BlockNotice = (a, l) => Ms2Godot.Net.LiveSession.Instance?.Blocks.Blocked(a, l) == true,
            ChatLine = text => ChatLog.AddSystemLine(text, Ms2.Ui.Hud.TalkKind.SystemNotice),   // FUN_1412751b0(text, 0x14)
            Post = Ms2Godot.Net.ProfileImageService.Post,
            ReadFileAsync = Ms2Godot.Net.ProfileImageService.ReadUgcFileAsync,
            PrepareUploadAsync = Ms2Godot.Net.ProfileImageService.PrepareUgcUploadAsync,
            CancelPosts = Ms2Godot.Net.ProfileImageService.CancelUploads,
            FindItem = uid => Ms2Godot.Net.LiveSession.Instance?.Items.Get(uid),
            ItemIconChanged = uid => Ms2Godot.Net.LiveSession.Instance?.Items.NotifyChanged(uid),
            SendProfileKey = key => Ms2Godot.Net.LiveSession.Instance?.SendUgc(new Ms2.Net.Packets.UgcProfileImageRequest(key)),
            SendWeddingProfileKey = key => Ms2Godot.Net.LiveSession.Instance?.SendUgc(new Ms2.Net.Packets.UgcWeddingProfileImageRequest(key)),
            WeddingEnabled = () => Ms2Godot.Net.LiveSession.Instance?.Wedding.IsEnabled() ?? true,
            WeddingProxyState = () => Ms2Godot.Net.LiveSession.Instance?.Wedding.ProxyState ?? 0,
            WeddingDialog = () => WeddingOpen ? weddingSide : null,
            SendUploadFailed = () => Ms2Godot.Net.LiveSession.Instance?.SendUgc(new Ms2.Net.Packets.UgcUploadFailedRequest()),
            GuildId = () => GuildState().GuildId,
            GuildDialog = () => guild,
            GuildPosterPreview = (name, thumb) => Ms2Godot.Net.LiveSession.Instance?.GuildPosters.ShowFile(name, thumb),
            GuildPosterRestore = name => Ms2Godot.Net.LiveSession.Instance?.GuildPosters.Restore(name),
            SendUpload = SendUgcMode1,
            SendBannerReserve = req => Ms2Godot.Net.LiveSession.Instance?.SendUgc(req),
            OpenWebUrl = WebBrowser.OpenExternal,   // FUN_1418fe1c0 (uicommon.cpp:705): ShellExecute of the address
            BannerPreview = (id, path) => Field.Active?.BannerPictures?.ShowFile(id, path) == true,
            BannerRestore = id => Field.Active?.BannerPictures?.Restore(id),
            PlayerName = () => Ms2Godot.Net.LiveSession.Instance?.Me.User?.Name ?? "",
            FeatureEnabled = id => hudModel.IsFeatureEnabled(id),
            CanPay = UgcCanPay,
            ServerTime = () => Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            SendConfirm = c => Ms2Godot.Net.LiveSession.Instance?.SendUgc(new Ms2.Net.Packets.UgcConfirmRequest(UgcHead(c))),
            LobbyProfile = (id, key) => GD.Print($"ugc: the lobby's profile key for {id} is not in the field"),
            SaveBuffer = SaveBackBuffer,
        };
        WireBannerPictures(m.BannerPictures);
        return ugc = m;
    }

    /// <summary>The banners' pictures to the downloads, the field and the session (CUgcManager's banner map and its draw).</summary>
    static void WireBannerPictures(Ms2.Ui.Hud.UgcBannerPictures pictures)
    {
        pictures.Exists = Ms2Godot.Net.ProfileImageService.FieldBannerExists;                    // FUN_141887dc0's PathFileExistsW
        pictures.HasEntity = id => Ms2Godot.Net.LiveSession.Instance?.BannerRegistry.Find((uint)id) != null;
        pictures.FieldId = () => Ms2Godot.Net.LiveSession.Instance?.FieldId ?? 0;
        pictures.HasDefault = () => Ms2Godot.World.FieldBannerPictures.DefaultPicture != null;   // m_spDefaultTexture
        pictures.DownloadRequested += (kind, key, name) =>                                         // DownloadBannerImage
            Ms2Godot.Net.ProfileImageService.FetchFieldBanner(kind, key, name, ok => pictures.Downloaded(kind, key, ok));
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.BannerPictures = pictures;
        Field.Active?.BannerPictures?.Bind(pictures);
    }

    /// <summary>CInteractGuildPosterObject::vfunc_10's CUgcManager::OpenGuildPosterUpload(name, house poster id).</summary>
    void OpenGuildPosterUpload(string name, int housePosterId) => Ugc().OpenGuildPosterUpload(name, housePosterId);

    /// <summary>CUgcUpload::Write's fields of an upload: the kind, its user, uid, name, type and the web host's answer path.</summary>
    static Ms2.Net.Packets.UgcUploadHead UgcHead(Ms2.Ui.Hud.UgcUploadCtrl c) =>
        new((byte)c.Kind, c.User.Type, c.User.AccountId, c.User.CharacterId, c.Uid, c.Name, (byte)c.UploadType, c.Path);

    /// <summary>FUN_1418ff110(currency, amount, true) (uicommon.cpp:1160-1165) for the banner's pay types: HasEnoughCurrency
    /// (case 3 merat, case 10 red merat or merat, uicommon.cpp:971-996), and a shortfall of 3 or 10 asks about the lack of
    /// merat (nOpt 1, ShowLackCurrencyMessage :1084-1088).</summary>
    bool UgcCanPay(int payType, long amount)
    {
        if (!hudModel.HasLocalPlayer) return false;
        // GetCurrencyAmount (uicommon.cpp:1020) picks currency 10's balance: the red merat when it covers the amount, else the merat
        bool ok = payType is 1 or 3 or 9 or 10
            && Ms2.Ui.Shop.CurrencyWallet.Amount(hudModel.Player, payType, amount, () => 0, () => 0) >= amount;
        if (!ok && payType is 3 or 10) SmartPushNotices.ShowLackMeratAsk();
        return ok;
    }

    /// <summary>CUgcManager::SendUGCMode1 (@0x141883170, ugcmanager_4.cpp:1441): dispatches viewer vfunc_6 packet layout by viewer kind.</summary>
    static void SendUgcMode1(Ms2.Ui.Hud.UgcUploadCtrl c)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null || c == null) return;
        var head = UgcHead(c);
        switch (c.Viewer)
        {
            case Ms2.Ui.Hud.UgcItemViewer iv:
                live.SendUgc(new Ms2.Net.Packets.UgcItemUploadRequest(c.ItemUid, head, iv.ItemUid, iv.ItemId, iv.Count, iv.Name,
                    iv.Rarity, iv.Price, iv.Flags == 1));
                break;
            case Ms2.Ui.Hud.UgcBlueprintImageViewer bv:
                live.SendUgc(new Ms2.Net.Packets.UgcBlueprintUploadRequest(c.ItemUid, head, bv.BlueprintUid, bv.ItemUid, bv.ItemId, bv.Name));
                break;
            case Ms2.Ui.Hud.GuildMarkUploadViewer gm:
                live.SendUgc(new Ms2.Net.Packets.UgcUploadRequest(c.ItemUid, head, gm.GuildId));
                break;
            case Ms2.Ui.Hud.GuildPosterUploadViewer gp:
                live.SendUgc(new Ms2.Net.Packets.UgcGuildPosterUploadRequest(c.ItemUid, head, gp.GuildId, gp.Index));
                break;
            case Ms2.Ui.Hud.BannerUploadViewer bv:
                live.SendUgc(new Ms2.Net.Packets.UgcBannerUploadRequest(head, bv.BannerId, bv.Reserves));
                break;
        }
    }

    void ShowSystemText(string text)
    {
        if (SystemText == null) return;
        systemNotices++; lastSystemNotice = text;
        SystemText.ShowMessage(text, Ms2.Ui.Hud.SystemTextController.Warning, 0);
    }

    /// <summary>CUIService::ToggleDialog(0x4e56) when it is not up: the upload dialog's movie over the HUD.</summary>
    void OpenUploadDialog()
    {
        if (GuideRefusesOpen("UGCImageUploadDialog")) return;
        if (uploadDialogMovie != null) { uploadDialogMovie.Host.Unload(); uploadDialogMovie.QueueFree(); uploadDialogMovie = null; }
        var c = new Ms2.Ui.Hud.UgcImageUploadController(Ugc())
        {
            Money = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,   // DAT_143ab2898, UploadFile's banner check
        };
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (uploadDialogMovie == m) uploadDialogMovie = null;
        };
        uploadDialog = c; uploadDialogMovie = m;
        uiRoot.AddChild(m);
    }

    Ms2.Ui.Hud.UgcItemEditDialogController ugcItemEdit;   // UIUGCItemEditDialog (0x4e69) while its movie is loaded
    bool ugcTermsAgreed;   // UIGameMenuDialog::m_bFlag258: the ugc terms were agreed from the design entry this session

    /// <summary>
    /// The game menu design entry, UIGameMenuDialog::FUN_14193bbe0 (uigamemenudialog.cpp:1881): close the item design dialog when it is
    /// open, else open it when the terms were agreed, else the ugc terms box ("$s_msgbox_ugc_turms_content", type 0x1e, title
    /// "$s_msgbox_ugc_turms_title"; the movie resolves the keys). Its answer FUN_14193d8a0 (:2256) opens the dialog on button 0 and marks the
    /// terms agreed, after <see cref="Ms2.Ui.Hud.UgcTermsGuide"/> (FUN_141900c80: buttons 2/3 open the story book and the web page and keep the
    /// box). The ResetOpendUgcTerms user command clears the flag (ChatLog.CommandHooks.ResetUgcTerms).
    /// </summary>
    void ToggleUgcDesign()
    {
        if (ugcItemEdit is { IsClosed: false }) { ugcItemEdit.Close(); return; }
        if (ugcTermsAgreed) { OpenUgcItemEdit(); return; }
        var box = MessageBoxQueue.CreateWithCallback("$s_msgbox_ugc_turms_content", 0x1e, (button, _) =>
        {
            bool close = NewUgcTermsGuide().Answer(button);
            if (button == 0) { OpenUgcItemEdit(); ugcTermsAgreed = true; }
            return close;
        });
        box.Title = "$s_msgbox_ugc_turms_title";
        MessageBoxQueue.Show(box);
    }
    MovieDialog ugcItemEditMovie;

    /// <summary>FUN_141900c80 for this hud: the UGCInfo constants, the cartoon dialog and the external browser.</summary>
    Ms2.Ui.Hud.UgcTermsGuide NewUgcTermsGuide() => new()
    {
        StoryBookId = hudModel.Tables.UgcInfoStoryBookId,
        DetailViewPage = hudModel.Tables.UgcInfoDetailViewPage ?? "",
        ExpandUrlPrefix = WebBrowser.Service.ExpandUrlPrefix,
        OpenExternal = WebBrowser.OpenExternal,
        OpenBook = id => CartoonBookState.OpenBook(id, 0x22, 0, CartoonOpen ? cartoon : null, OpenCartoon),
        CloseBookIfShown = id => { if (CartoonOpen && CartoonBookState.BookId == id) cartoon.Close(); },
    };

    /// <summary>CBanTextChecker::FUN_140225630: the UGC item name check bounded by UgcNameLengthMin / UgcNameLengthMax; null when it passes.</summary>
    string UgcItemNameError(string text) =>
        (partyNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language))
            .CheckItemName(text, hudModel.Tables.UgcNameLengthMin, hudModel.Tables.UgcNameLengthMax, out var msg) == 0 ? null : msg ?? "";

    List<Ms2.Ui.Hud.UgcDesignInfo> UgcDesignInfos()
    {
        var list = new List<Ms2.Ui.Hud.UgcDesignInfo>();
        foreach (var r in hudModel.Tables.UgcDesigns.All) list.Add(r.Info);
        return list;
    }

    static int EmptyBagCells(Ms2.Net.Packets.InventoryView view, int tab)
    {
        if (view == null) return 0;
        var cells = view.Cells(tab);
        int n = 0;
        for (int i = 0; i < cells.Count; i++) if (cells[i].Empty) n++;
        return n;
    }

    /// <summary>The bag tab's name for the full-bag box 0xa01 (CStringTable::GetInventoryTabName): no open bag window is needed.</summary>
    string InventoryTabName(int tab) => InventoryController.InventoryTabName(hudModel.Tables, tab);

    /// <summary>
    /// CUIService::ToggleDialog(0x4e69) after CUgcManager::OpenEquipUpload: the item design dialog's movie over the HUD, for the bag item of
    /// <paramref name="editItem"/> (SetEditItem, invenslot.cpp:793; null = a new design). The name check is FUN_140225630 (:1763) and the
    /// bag room check reads the live inventory (uimeratmarketcommon.cpp:425-453); the avatar preview is <see cref="BindUgcItemEditAvatar"/>.
    /// The item upload post is the manager's (<see cref="Ms2.Ui.Hud.UgcManager.SendItemUpload"/>); the design rows are the UGCDesign
    /// table's.
    /// </summary>
    public Ms2.Ui.Hud.UgcItemEditDialogController OpenUgcItemEdit(Ms2.Ui.Items.Item editItem = null)
    {
        if (ugcItemEdit is { IsClosed: false }) return null;
        if (GuideRefusesOpen("UGCItemEditDialog")) return null;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new Ms2.Ui.Hud.UgcItemEditDialogController(Ugc())
        {
            Design = id => hudModel.Tables.UgcDesigns.Get(id)?.Info,
            Designs = UgcDesignInfos,
            ContentKind = id => hudModel.Tables.Items.Get(id) is not { } d ? 0
                : d.IsEquip ? 1 : d.IsInstallItem ? 2 : d.IsRideItem ? 7 : 0,   // GetContentKind (@0x141b432f0, uiugcitemeditdialog.cpp:1635)
            BanText = UgcItemNameError,   // uiugcitemeditdialog.cpp:1763
            EmptySlotCount = tab => EmptyBagCells(live?.Inventory, tab),   // FUN_140ebcc20 (uimeratmarketcommon.cpp:425-453)
            ItemTab = id => live?.Inventory?.TabOfItem(id) ?? -1,
            InventoryTabName = InventoryTabName,
            Categories = UgcItemCategories,
            EditItem = editItem,
            SendItemUpload = Ugc().SendItemUpload,   // CUgcManager::SendItemUpload (@0x141881b90, ugcmanager_4.cpp:1110)
            AddGuideTrigger = t => Ms2.Ui.Guide.GuideManager.Current?.AddTrigger(t, 0, 0),
            LackCurrency = UgcItemLackCurrency,   // FUN_1418ff110(price type, price, true)'s notice (uiugcitemeditdialog.cpp:1111-1153)
            Voucher = () => BagFirstByTag(5) is { } v ? hudModel.Tables.ItemName(v.ItemId) ?? "" : null,   // the first tag-5 item (FUN_141b40300)
            VoucherCount = () => BagCountOfTag(5),   // GetItemCountByTag(5, 0) (uiugcitemeditdialog.cpp:1121)
            Gender = () => hudModel.HasLocalPlayer ? hudModel.Player.Gender : -1,   // the local player's gender (CreateAvatar, GetGenderList)
            JobGroup = () => hudModel.HasLocalPlayer ? hudModel.Player.JobGroup : 10,   // GetModelIndexForItem (@0x141b42b20, uiugcitemeditdialog.cpp:1569)
            RotateLimit = avatarLimit ??= Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(assets.Packs),   // UIAvatarPC::vfunc_1 (:2551)
            SaleRate = () => live?.GameRuleSales.UgcDesignRate ?? 0,   // GetSaleUgcDesignRate (@0x14047bab0)
        };
        if (!c.Open()) return null;
        if (ugcItemEditMovie != null) { ugcItemEditMovie.Host.Unload(); ugcItemEditMovie.QueueFree(); ugcItemEditMovie = null; }
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        // NotifyGameEventChanged while the window is open: a design sale that came or went redraws the list (OnGameEventChanged :1918)
        Action<int, string, int> gameEventChanged = (_, name, _) => { if (ugcItemEdit == c) c.OnGameEventChanged(name); };
        if (live != null) live.EventStates.Changed += gameEventChanged;
        c.Unloaded += () =>
        {
            if (live != null) live.EventStates.Changed -= gameEventChanged;
            m.Host.Unload();
            m.QueueFree();
            if (ugcItemEditMovie == m) ugcItemEditMovie = null;
            gameMenu?.OnDialogClosed(0x4e69);
        };
        ugcItemEdit = c; ugcItemEditMovie = m;
        BindUgcItemEditAvatar(c, m);
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4e69);
        return c;
    }

    /// <summary>ShowLackCurrencyMessage (uicommon.cpp:1068) of an item design's price type, nOpt 1 (FUN_1418ff110 for 3 and 10).</summary>
    void UgcItemLackCurrency(int currency)
    {
        switch (currency)
        {
            case 1: SystemNoticeText(MessageBoxData.Common(0x34)); break;   // uicommon.cpp:1074: FUN_141275260(0x34, 1, 1)
            case 3: case 10: SmartPushNotices.ShowLackMeratAsk(); break;   // CUIService::ShowLackMeratAsk
            case 9: SystemNotice("s_err_lack_redmerat"); break;             // uicommon.cpp:1106: ShowSystemNotice(..., 1, 1)
        }
    }
    /// <summary>The item design dialog's 5-model preview, for the live check: the drawn view, null before one is made.</summary>
    public UgcItemEditPreview UgcItemEditView { get; private set; }

    /// <summary>
    /// The item design dialog's render target (LoadRenderTarget @0x141b3cd10: "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;"):
    /// <see cref="UgcItemEditPreview"/> manages all 5 preview models (0 default own-gender body, 1 local player PC, 2 default
    /// opposite-gender body, 3 cube, 4 mount), UGC texture preview, and two-frame thumbnail capture; closing frees the
    /// render target and model nodes while ModelBuilder.Ui reuses cached NIFs on repeat opens.
    /// </summary>
    void BindUgcItemEditAvatar(Ms2.Ui.Hud.UgcItemEditDialogController c, MovieDialog m)
    {
        string avatar = "img://" + m.Host.Id + ":avatar/";
        UgcItemEditPreview view = null;
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase)) return null;
                if (view == null && AvatarView.SizeOf(url) is { } size
                    && (view = UgcItemEditPreview.Create(assets.Packs, Settings.NifXml, hudModel.Tables, size, c)) != null)
                {
                    AddChild(view);
                    UgcItemEditView = view;
                    if (c.ModelIndex >= 0) view.ShowModel(c.ModelIndex);
                }
                return view?.Image;
            };
        c.ModelChanged = model => view?.ShowModel(model);
        c.ItemWorn = id => view?.RefreshItem(id);
        c.PreviewTexture = file => view == null || view.ApplyPreviewTexture(file.Path);
        c.RestoreTexture = () => view?.RestorePreviewTexture();
        c.CaptureRenderTarget = (l, t, r, b, path) => view != null && view.CaptureRect(l, t, r, b, path);
        c.Unloaded += () => { view?.QueueFree(); view = null; UgcItemEditView = null; };
    }

    Ms2.Ui.Hud.UgcBlueprintCreateDialogController blueprintCreate;   // UIItemBlueprintCreateDialog (0x4f7b) while its movie is loaded
    MovieDialog blueprintCreateMovie;

    /// <summary>
    /// CUIService::ToggleDialog(0x4f7b) after OpenForItem: the blueprint creation dialog's movie over the HUD for the bag item of
    /// <paramref name="itemUid"/> (0 = a new blueprint). The edited item's upload starts the manager's upload (FUN_141882020) and the icon
    /// copy is the manager's SaveIconImage.
    /// </summary>
    public Ms2.Ui.Hud.UgcBlueprintCreateDialogController OpenBlueprintCreate(long itemUid = 0)
    {
        if (blueprintCreate is { IsClosed: false }) return null;
        if (GuideRefusesOpen("ItemBlueprintCreateDialog")) return null;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new Ms2.Ui.Hud.UgcBlueprintCreateDialogController(Ugc())
        {
            Design = id => hudModel.Tables.UgcDesigns.Get(id)?.Info,
            FindItem = uid => live?.Items.Get(uid) is { } e ? Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) : null,
            BanText = UgcItemNameError,   // uiitemblueprintcreatedialog.cpp:5399: FUN_140225630, the UGC item name check
            Send = p => live?.SendUgc(p),
            SendItemUpload = _ => Ugc().StartUpload(),   // FUN_141882020 (uiitemblueprintcreatedialog.cpp:5436)
            SaveIconImage = p => Ugc().SaveIconImage(p),   // SaveIconImage (@0x14186cc30, ugcmanager_1.cpp:1013)
            ItemLine = (item, count) => ChatLog.AddTakeItemLine(item, count),
        };
        c.OpenForItem(itemUid);
        if (blueprintCreateMovie != null) { blueprintCreateMovie.Host.Unload(); blueprintCreateMovie.QueueFree(); blueprintCreateMovie = null; }
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (blueprintCreateMovie == m) blueprintCreateMovie = null;
        };
        blueprintCreate = c; blueprintCreateMovie = m;
        uiRoot.AddChild(m);
        return c;
    }

    /// <summary>The scripted live run's upload dialog, while it is up.</summary>
    public Ms2.Ui.Hud.UgcImageUploadController UploadDialog => uploadDialog is { IsClosed: false } ? uploadDialog : null;

    /// <summary>A scripted click in the upload dialog at the fraction (<paramref name="fx"/>, <paramref name="fy"/>) of a
    /// member's bounds (the list's first cell, the upload button); false while the dialog or the member is not there.</summary>
    public bool ClickUploadDialog(string member, double fx = 0.5, double fy = 0.5)
    {
        if (UploadDialog == null || uploadDialogMovie is not { } m) return false;
        if (m.Host.Child(member, m.Host.Entity) is not Ms2.Avm2.Flash.AsDisplayObject o) return false;
        var b = o.GetBounds(null);
        m.Player.Click(b.X + b.W * fx, b.Y + b.H * fy);
        return true;
    }

    /// <summary>The scripted live run's character window click on the profile picture (open the window first; false while
    /// it is not up).</summary>
    public bool ClickChangeProfile()
    {
        if (myInfo == null || myInfo.IsClosed) { OpenMyInfo(); return false; }
        myInfo.OnCallback("onchangeprofile", System.Array.Empty<object>());
        return true;
    }

    /// <summary>The scripted live run's chat line: typed into the first chat window and sent as Return would
    /// (<see cref="Ms2.Ui.Hud.MessengerController.SubmitLine"/>); false without a window.</summary>
    public bool SubmitChatLine(string line)
    {
        if (messengers.Count == 0) return false;
        messengers[0].Side.SubmitLine(Ms2.Ui.Hud.MessengerController.Escape(line), "");
        return true;
    }

    /// <summary>
    /// The scripted live run's item link, step 1: the inventory opened (as I does) and the first tab holding an item
    /// selected. False without a live bag holding one; with an empty bag the last worn piece is first taken off (the
    /// unequip request), so a later call finds it there.
    /// </summary>
    public bool OpenInventoryOnAnItem()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var view = live?.Inventory;
        if (view == null) return false;
        if (Enumerable.Range(0, Ms2.Net.Packets.ItemBook.Tabs).All(t => view.Used(t) == 0))
        {
            var worn = live.Me.Equips?.Where(e => !e.IsBadge).OrderByDescending(e => (int)e.Slot).FirstOrDefault();
            if (worn != null) { GD.Print($"live: bag empty, taking off {worn.Id} ({worn.Uid})"); view.RequestUnequip?.Invoke(worn.Uid); }
            return false;
        }
        if (inventory == null || inventory.IsClosed) OpenInventory();
        if (inventory?.Host == null) return false;
        for (int i = 0; i < inventory.Tabs.Count; i++)
            if (view.Used(inventory.Tabs[i].Tab) > 0)
            {
                inventory.ShowTab(inventory.Tabs[i].Tab);
                return true;
            }
        return false;
    }

    /// <summary>The scripted live run's group chat: the browser movie's OnCreateDefaultGroupMessenger call (its insert button).</summary>
    public void CreateGroupChat() => groupBrowser?.OnCallback("OnCreateDefaultGroupMessenger", System.Array.Empty<object>());

    /// <summary>The scripted live run's invite button: the current group window's (else the last one's) OnShowInviteDialog.</summary>
    public string OpenGroupInviteDialog()
    {
        var windows = groupBrowser?.Windows.ToList();
        var w = windows?.FirstOrDefault(x => x.Name == ChatLog.GetCurrentName()) ?? windows?.LastOrDefault();
        if (w?.Host == null) return "no group window";
        w.OnCallback("OnShowInviteDialog", System.Array.Empty<object>());
        return GroupInviteOpen ? $"open for chat {groupInvite.GroupId}" : "not open";
    }

    /// <summary>The scripted live run's invite: the name typed into the open invite dialog, then Enter (its vfunc_13).</summary>
    public string InviteFromGroupDialog(string name)
    {
        if (!GroupInviteOpen || groupInvite.Host?.Entity == null) return "no invite dialog";
        var h = groupInvite.Host;
        h.Set(h.Child("m_textInput"), "text", name);
        return groupInvite.OnKey(true) ? "sent" : "keys not taken";
    }

    /// <summary>
    /// The scripted live run's group chat line: in the current group window (else the last one), shown first from its browser
    /// row when minimized (an invited chat's window opens minimized; the row's OnToggleDialog), Return to focus the input
    /// when it is not, the text typed, Return to send. False with no loaded group window.
    /// </summary>
    public bool SubmitGroupLine(string text)
    {
        var windows = groupBrowser?.Windows.ToList();
        var w = windows?.FirstOrDefault(x => x.Name == ChatLog.GetCurrentName()) ?? windows?.LastOrDefault();
        if (w?.Host == null) return false;
        if (w.Minimized) groupBrowser.OnCallback("OnToggleDialog", new object[] { w.Name });
        ChatLog.MakeCurrent(w.Name);
        if (!w.InputActive) w.OnKey(Ms2.Ui.Hud.MessengerController.DikReturn, false);
        var h = w.Host;
        h.Set(h.Get(h.Child("m_textInput"), "textField"), "text", text);
        return w.OnKey(Ms2.Ui.Hud.MessengerController.DikReturn, false);
    }

    /// <summary>Return in the first chat window, unfocused: after a whisper the input starts the next one to its target.</summary>
    public void PressChatReturn()
    {
        if (messengers.Count > 0) messengers[0].Side.OnKey(Ms2.Ui.Hud.MessengerController.DikReturn, false);
    }

    /// <summary>
    /// Step 2: the movie's notifySlotShiftClick on the first slot of the shown tab holding an item (InvenSlot::vfunc_15 links
    /// it into the chat input), then Return in the first chat window; the linked item's uid, 0 when nothing was linked.
    /// </summary>
    public long ShiftClickFirstItemAndSend()
    {
        var view = Ms2Godot.Net.LiveSession.Instance?.Inventory;
        if (view == null || inventory == null || inventory.IsClosed || messengers.Count == 0) return 0;
        var cells = view.Cells(view.Tab);
        for (int i = 0; i < cells.Count; i++)
        {
            if (cells[i].Empty) continue;
            inventory.OnCallback("notifySlotShiftClick", new object[] { Ms2.Ui.Hud.InventoryController.SlotName(i) });
            var side = messengers[0].Side;
            if (side.InputLinks.Count == 0) return 0;
            GD.Print($"live: chat input links {side.InputLinks[0]}");
            side.OnKey(Ms2.Ui.Hud.MessengerController.DikReturn, false);
            return cells[i].Uid;
        }
        return 0;
    }

    /// <summary>
    /// The messenger movie's getUserData callback for a chat link kind (what the movie calls after a click on the link),
    /// answered by the first chat window. For the log: the kind and the answer's keys.
    /// </summary>
    public string ChatUserDataScripted(string kind, params string[] args)
    {
        if (messengers.Count == 0) return "no chat window";
        var answer = messengers[0].Side.GetUserData(kind, args);
        return kind + " " + string.Join(",", args) + " -> " + (answer == null ? "nothing" : string.Join(",", answer.Keys));
    }

    /// <summary>
    /// A left click on a chat link in the first chat window, as the messenger movie's showTooltipTextLinkEvent runs it (scripted
    /// for the log; a real click on the link dispatches the TextEvent.LINK, Player.LinkClick): the movie's TooltipManager destroyTooltipByOwner, then
    /// createTooltip with MS2DataModel.getUserData of <paramref name="request"/> and <paramref name="args"/>, on the chat
    /// output's text field. "getTooltip"(uid) is an item link, "getAchieve"(id, grade, text, date) a trophy link; either
    /// pinned tooltip, with its close button, opens in the tooltip movie. For the log.
    /// </summary>
    public string PinChatLinkScripted(string request, params string[] args)
    {
        if (messengers.Count == 0) return "no chat window";
        var p = messengers[0].Movie.Player;
        var rt = p.RT;
        var output = messengers[0].Side.Host?.Child("m_textOutput");
        if (Ms2.Avm2.Rt.IsNullish(output) || rt.GetProperty(output, Ms2.Avm2.Name.Public("textField")) is not Ms2.Avm2.Flash.AsDisplayObject field)
            return "no chat output field";
        // TooltipManager.init(stage) gives the instance Main.addedToStage started (ms_instance)
        if (rt.GetClass("scaleform.ms2.manager.TooltipManager") is not { } tm) return "no TooltipManager class";
        var manager = p.Call(tm, "init", p.Stage);
        if (Ms2.Avm2.Rt.IsNullish(manager)) return "no tooltip manager";
        var id = p.Call(rt.GetClass("scaleform.ms2.common.CommonDef"), "getID", field);
        var data = p.Call(rt.GetClass("scaleform.ms2.Data.MS2DataModel"), "getUserData", new object[] { id, request }.Concat(args).ToArray());
        var what = request + " " + string.Join(",", args);
        if (Ms2.Avm2.Rt.IsNullish(data)) return what + " gave nothing";
        long errors = rt.ErrorCount;
        // both methods are not public names of the class: call them in the namespace their trait has
        object CallOwn(string local, params object[] args)
        {
            var ns = (manager as Ms2.Avm2.AsObject)?.Traits?.All.FirstOrDefault(b => b.Local == local && b.Kind == Ms2.Avm2.BindingKind.Method)?.Ns ?? Ms2.Avm2.Ns.Public;
            object r = null;
            rt.Guard("invoke " + ns + "::" + local, () => r = rt.CallProperty(manager, new Ms2.Avm2.Name(local, new[] { ns }), args));
            return r;
        }
        CallOwn("destroyTooltipByOwner", field);
        CallOwn("createTooltip", data, field);
        var shown = Ms2.Ui.UiHost.Tooltips is Ms2.Ui.TooltipController t ? t.Open.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "no tooltip movie";
        var failed = rt.ErrorCount > errors ? "; " + string.Join("; ", rt.ErrorsSince(errors)) : "";
        return $"{what} -> createTooltip on {field.name}, tooltip movie open {shown}{failed}";
    }

    static Ms2.Ui.Hud.AvatarRotateLimit avatarLimit;   // UIAvatarPC::vfunc_1's constants, read once

    /// <summary>
    /// CKeyTable::IsActionKeyDown (keytable.cpp:1037): any key bound to the action is held. The bound keys are client key ids
    /// (<see cref="GodotKeyOfId"/>). MS2InputService::IsKeyDownGated's combo-key and key-group test is not modelled. Like the
    /// client's it does not test the text-field mask (a caller that must yield goes through Unk_PCMove::FUN_141683ef0, here
    /// InputBlock.Active). null while the model has no key table (none made yet, or one made without packs): the own pc's reader
    /// then uses DefaultKey.xml's keys (<see cref="Ms2Godot.Movement.MoveInput.ActionKeyDown"/>).
    /// </summary>
    bool? TableActionDown(long action) =>
        hudModel?.Keys is { IsEmpty: false } keys ? keys.IsActionKeyDown(action, KeyIdDown) : null;

    /// <summary>
    /// CKeyTable::IsActionKeyPressed (keytable.cpp:1079) over a key event: a key the table binds to the action is the event's key
    /// (<see cref="EventIsKey"/>, WasKeyPressedGated). null while the model has no key table (<see cref="TableActionDown"/>).
    /// </summary>
    bool? TableActionPressed(long action, InputEventKey e)
    {
        if (hudModel?.Keys is not { IsEmpty: false } keys) return null;
        pressedEvent = e;
        try { return keys.IsActionKeyPressed(action, eventIsKey ??= PressedEventIsKey); }
        finally { pressedEvent = null; }
    }

    InputEventKey pressedEvent;   // the key event TableActionPressed is reading; the cached delegate takes it from here (0 B per read)
    Func<int, bool> eventIsKey;
    bool PressedEventIsKey(int id) => EventIsKey(pressedEvent, id);

    /// <summary>The dialogs' action key read (their ActionKeyDown): <see cref="TableActionDown"/>, false without a key table.</summary>
    bool ActionKeyDown(int action) => TableActionDown(action) == true;

    /// <summary>The keyboard's IsKeyDown(key, false, 0) for the guide: the client key's physical key is held, with no text
    /// field gate (the guide's Next and Input conditions test the focus themselves).</summary>
    static bool GuideKeyDown(int id) => id != 0 && KeyIdDown(id);

    /// <summary>The sides of the Ctrl, Shift, Alt and Windows keys from the key events (<see cref="TrackKeySides"/>); one for
    /// the process, cleared when the window loses the focus and when the scene leaves the tree.</summary>
    static readonly Ms2.Ui.KeySides keySides = new();

    Func<long, InputEventKey, bool?> moveActionKeyPressed;   // the edge read this scene gave MoveInput; given back in _ExitTree
    Func<long, bool?> moveActionKeyDown;   // the move keys' read this scene gave MoveInput; given back in _ExitTree

    /// <summary>A key event that names its side (InputEventKey.Location) sets that side's held flag (<see cref="IdOfKey"/>).</summary>
    static void TrackKeySides(InputEvent e)
    {
        if (e is InputEventKey { Echo: false } k && k.Location != KeyLocation.Unspecified && (!k.Pressed || Ms2Godot.Movement.MoveInput.IsAppActive))
            keySides.Set(IdOfKey(k), k.Pressed);
    }

    /// <summary>
    /// NiInputKeyboard::KeyIsDown of a client key id: its physical key is held, and for a key with a left and a right id
    /// (Ctrl, Shift, Alt, Windows) the id's own side is (<see cref="Ms2.Ui.KeySides"/>): a binding on the left Ctrl is not held
    /// while only the right Ctrl is down. A game pad key or combo key reads the pad (<see cref="Ms2.Ui.PadInput"/>, gated as
    /// IsKeyDownGated: a button under a held modifier is up); false for any other id. A clicked quick slot's key is down
    /// from its injected press to its release (<see cref="TickClickedKeys"/>).
    /// </summary>
    static bool KeyIdDown(int id) => Ms2Godot.Movement.MoveInput.IsAppActive && (clickedKeys.Down(id) || touchKeys.Down(id) || (wheelKeyDown != 0 && wheelKeyDown == id) || (MouseButtonOfId(id) is { } mb ? Input.IsMouseButtonPressed(mb)   // IsKeyDown of a mouse key id (ms2inputservice.cpp:415)
        : GodotKeyOfId(id) is { } g ? keySides.IsDown(id, Input.IsPhysicalKeyPressed(g))
        : id > 0x91 && Ms2.Ui.PadInput.Shared.IsKeyDownGated(id)));   // a pad key or combo: MS2InputService::IsKeyDownGated

    /// <summary>A key event is the press or release of client key <paramref name="id"/>: its physical key, and its side when
    /// the event names one.</summary>
    static bool EventIsKey(InputEventKey k, int id) =>
        GodotKeyOfId(id) == k.PhysicalKeycode && (k.Location == KeyLocation.Unspecified || IdOfKey(k) == id);

    /// <summary>
    /// The Godot physical key of a client keyboard key id; null for an id that is no keyboard key (0, a mouse button, a game pad
    /// button), for a key Godot has no physical code for, and for an id the table does not name. The ids are Gamebryo's
    /// NiInputKeyboard::KeyCode, not DirectInput's (see <see cref="Ms2.Ui.KeyboardKeys"/>); built once from that table.
    /// </summary>
    static Key? GodotKeyOfId(int id) => (uint)id < (uint)GodotKeysById.Length ? GodotKeysById[id] : null;

    static readonly Key?[] GodotKeysById = BuildGodotKeysById();

    static Key?[] BuildGodotKeysById()
    {
        var keys = new Key?[Ms2.Ui.MouseKeys.EndId];
        for (int id = 0; id < Ms2.Ui.KeyboardKeys.Count; id++)
            keys[id] = Ms2.Ui.KeyboardKeys.PhysicalKeyName(id) is { } name && Enum.TryParse<Key>(name, out var key) ? key : null;
        for (int id = Ms2.Ui.MouseKeys.FirstNamedId; id < keys.Length; id++)
            if (MouseButtonOfId(id) != null)       // the extra buttons 0xcd..0xcf have no Godot button, so no key event: they stay unmapped
                keys[id] = MousePseudoKey(id - Ms2.Ui.MouseKeys.FirstNamedId);     // the mouse buttons' key events (HudScene.MouseKeys)
        for (int id = Ms2.Formats.Options.WheelKeys.FirstId; id < Ms2.Formats.Options.WheelKeys.EndId; id++)
            keys[id] = WheelPseudoKey(id - Ms2.Formats.Options.WheelKeys.FirstId);    // the wheel keys' events (HudScene.MouseKeys)
        return keys;
    }

    /// <summary>The end of the key id range the key reads walk (CKeyTable::InitKeys, keytable.cpp:622: ids 1..0xcf): the keyboard
    /// ids and the mouse button ids after them, so a cast, a quick slot, a glide exit and a held skill key see a bound mouse key.</summary>
    internal static int KeyIdEnd => GodotKeysById.Length;

    // ---- inventory: uiinventorydialog run by its own ActionScript, UIInventoryDialog's C++ side as InventoryController --

    MovieDialog inventoryMovie;                 // from open until OnEndClose
    Ms2.Ui.Hud.InventoryController inventory;

    /// <summary>
    /// The bind boxes' yes (UIMessageBox::HandleUseBindFuncItemButton / HandleUseBindEquipItemButton /
    /// HandleUseBindGemEquipItemButton, uimessagebox.cpp:1868-1925) find the item in the global inventory (g_143ab2a90) and
    /// use or put it on, whether or not a window is open. Here they go to the last inventory and character window controllers:
    /// those stay after their window closes, and what the confirm reads (the live inventory, the HUD model) is not the
    /// window's. Set on the one message box layer when the HUD is built and again at each window open (the layer may be made
    /// later); cleared when the HUD leaves, since the layer outlives it. No controller yet: the handler's 0 (no box of that
    /// kind can be up).
    /// </summary>
    void BindBoxAnswers()
    {
        if (MessageBoxLayer.Instance?.Controller is not { } boxes || unbindBoxAnswers != null && boundBoxes == boxes) return;
        unbindBoxAnswers?.Invoke();
        Func<long, bool> use = uid => ActiveInventory()?.ConfirmBindUse(uid) ?? false;
        // the bind-on-equip yes goes to the global inventory's request (liveEquip), the bag dialog's offline; its result and the
        // no go to the auto-equip's pending item (uimessagebox.cpp:1899)
        Func<long, uint, uint, int?> equip = (uid, slot, mode) => liveEquip != null ? liveEquip.ConfirmBindEquip(uid, slot, mode)
            : inventory?.ConfirmBindEquip(uid, slot, mode);
        Action<long, int> equipAnswered = (uid, result) => Ms2Godot.Net.LiveSession.Instance?.AutoEquip.OnBindEquipAnswered(uid, result);
        Func<long, int, bool> gem = (uid, slot) => myInfo?.ConfirmBindGemEquip(uid, slot) ?? false;
        Func<long, uint, bool> useBindItemSkill = UseBindItemSkill;
        boxes.UseBindItemSkill = useBindItemSkill;
        boxes.UseBindFuncItem = use; boxes.UseBindEquipItem = equip; boxes.UseBindGemEquipItem = gem; boxes.BindEquipAnswered = equipAnswered;
        Func<int, long, long, bool> bindPet = ItemRemakeScrollBindPet;     // HandleRemakeOptionScrollBindPetButton
        boxes.RemakeOptionScrollBindPet = bindPet;
        Func<int, long, bool> trainingBindPet = PetTrainingBindPet;      // HandleTrainingBindPetButton
        boxes.TrainingBindPet = trainingBindPet;
        Func<int, long, bool> composeBindPet = PetComposeBindPet;        // HandleComposeBindPetButton
        boxes.ComposeBindPet = composeBindPet;
        Func<int, long, bool> evolutionBindPet = PetEvolutionBindPet;    // HandleEvolutionBindPetButton
        boxes.EvolutionBindPet = evolutionBindPet;
        Func<int, long, bool> remakeOptionBindPet = PetRemakeOptionBindPet;    // HandleStudyBindPetButton ("remakeOptionBindPet")
        boxes.RemakeOptionBindPet = remakeOptionBindPet;
        Action<long> learnEmotion = uid => inventory?.ConfirmLearnEmotion(uid);
        boxes.LearnEmotion = learnEmotion;
        // HandleSummonBindPetButton: the bag dialog's item, else the bag's by uid (the slot's kind 0x26 pet box, an inventory not open)
        Func<long, int, bool> summonBindPet = (uid, button) => inventory?.ConfirmSummonBindPet(uid, button) == true || ConfirmBagBindPet(uid, button);
        boxes.SummonBindPet = summonBindPet;
        Action<long> learnSkill = uid => inventory?.ConfirmLearnSkill(uid);     // HandleLearnSkillButton
        boxes.LearnSkill = learnSkill;
        Action<long> useFunctionItem = uid => ActiveInventory()?.ConfirmUseFunctionItem(uid);
        boxes.UseFunctionItem = useFunctionItem;
        Action<long, string, long> openCurrencyOverflowAsk = (uid, name, _) => ActiveInventory()?.ShowCurrencyOverflowAsk(uid, name);
        boxes.OpenCurrencyOverflowAsk = openCurrencyOverflowAsk;
        Action saveDontAskFuncItem = () =>
        {
            GameOptions.Etc.LastCheckDontAskOpenBoxMessage = Ms2Godot.Net.LiveSession.Instance?.GameSession?.ServerTime
                ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            GameOptions.SaveCharacterSettings();
        };
        Action saveDontAskCurrencyOverflow = () =>
        {
            GameOptions.Etc.LastCheckDontAskCurrencyOverflow = Ms2Godot.Net.LiveSession.Instance?.GameSession?.ServerTime
                ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            GameOptions.SaveCharacterSettings();
        };
        boxes.SaveDontAskFuncItem = saveDontAskFuncItem;
        boxes.SaveDontAskCurrencyOverflow = saveDontAskCurrencyOverflow;
        Action itemLockConfirm = () => Ms2Godot.Net.LiveSession.Instance?.LockBook.Confirm();
        boxes.ItemLockConfirm = itemLockConfirm;
        Action bannerClose = () => microgame?.ToIdle();
        Action<int, string> answerRps = (b, _) => microgame?.RequestBoxResult(b);
        Action<int, uint, long> answerDance = (b, _, _) => microgame?.RequestBoxResult(b);
        boxes.BannerClose = bannerClose;
        boxes.AnswerRpsRequest = answerRps;
        boxes.AnswerCoupleDanceRequest = answerDance;
        Func<int, bool> featureEnabled = id => hudModel.IsFeatureEnabled(id);
        Action<long> destroyDollItem = ConfirmDestroyDollItem;
        boxes.FeatureEnabled = featureEnabled;
        boxes.DestroyDollItem = destroyDollItem;
        // HandleChangeGuildNameButton: CheckGuildName (CommonString GetChecker), ShowSystemNotice, the item used with the name
        Func<long, string, bool> useGuildName = (uid, name) => ActiveInventory()?.ConfirmGuildName(uid, name) ?? false;
        Func<string, string> checkGuildName = name => CommunityChecker().CheckGuildName(name, hudModel.Tables.GuildNameLengthMin,
            hudModel.Tables.GuildNameLengthMax, out var msg) == 0 ? null : msg ?? "";
        Action<string> boxNotice = SystemNoticeText;
        Func<long, string, bool> useOpenMassive = (uid, text) => ActiveInventory()?.ConfirmOpenMassive(uid, text) ?? false;     // HandleOpenMassiveButton
        boxes.UseOpenMassive = useOpenMassive;
        boxes.UseGuildNameItem = useGuildName; boxes.CheckGuildName = checkGuildName; boxes.SystemNotice = boxNotice;
        Action<long, string> useCharName = (uid, name) => ActiveInventory()?.ConfirmCharName(uid, name);     // HandleConfirmChangeCharNameButton
        boxes.UseCharNameItem = useCharName;
        // HandleRequestTradeExButton -> FUN_14185b8e0 (the answer); HandleTradeInButton -> the inventory's count check and add
        Action<long, bool> tradeAnswer = (id, yes) => Trades?.SendAnswer(id, yes);
        Action<long, int> tradeIn = (uid, n) => inventory?.TradeIn(uid, n);
        Func<long, int, bool> sellValid = (uid, n) => inventory?.IsItemCountValid(uid, n) ?? true;
        Action<long, int> drop = (uid, n) => inventory?.ConfirmDrop(uid, n);
        Action<long> destroy = uid => { if (Ms2Godot.Net.LiveSession.Instance?.Me != null) inventory?.ConfirmDestroy(uid); };   // no local player: nothing (uimessagebox.cpp:1357)
        Action<long, int> sellItem = (uid, n) => inventory?.SellCountStep(uid, n);
        Action<long, int> sellConfirm = (uid, n) => inventory?.SellConfirmStep(uid, n);
        boxes.RequestTradeAnswer = tradeAnswer; boxes.TradeIn = tradeIn;
        Action<long, int> storeIn = (uid, n) => store?.UseStoreIn(uid, n), storeOut = (uid, n) => store?.UseStoreOut(uid, n);
        Action<long, int, int> swapIn = (uid, slot, n) => store?.SwapStoreIn(uid, slot, n);
        Action<long, int, int> swapOut = (uid, slot, n) => store?.SwapStoreOut(uid, slot, n);
        Action<long> destroyStore = uid => { if (Ms2Godot.Net.LiveSession.Instance?.Me != null) store?.ConfirmDestroyStoreItem(uid); };
        boxes.UseStoreIn = storeIn; boxes.UseStoreOut = storeOut; boxes.SwapStoreIn = swapIn; boxes.SwapStoreOut = swapOut;
        boxes.DestroyStoreItem = destroyStore;
        boxes.ItemCountValid = sellValid; boxes.SellItem = sellItem; boxes.SellConfirm = sellConfirm;
        boxes.DropItem = drop; boxes.DestroyItem = destroy;
        boundBoxes = boxes;
        unbindBoxAnswers = () =>
        {
            if (boxes.UseBindFuncItem == use) boxes.UseBindFuncItem = null;
            if (boxes.UseBindItemSkill == useBindItemSkill) boxes.UseBindItemSkill = null;
            if (boxes.UseOpenMassive == useOpenMassive) boxes.UseOpenMassive = null;
            if (boxes.UseGuildNameItem == useGuildName) boxes.UseGuildNameItem = null;
            if (boxes.UseCharNameItem == useCharName) boxes.UseCharNameItem = null;
            if (boxes.CheckGuildName == checkGuildName) boxes.CheckGuildName = null;
            if (boxes.SystemNotice == boxNotice) boxes.SystemNotice = null;
            if (boxes.UseBindEquipItem == equip) boxes.UseBindEquipItem = null;
            if (boxes.BindEquipAnswered == equipAnswered) boxes.BindEquipAnswered = null;
            if (boxes.UseBindGemEquipItem == gem) boxes.UseBindGemEquipItem = null;
            if (boxes.RemakeOptionScrollBindPet == bindPet) boxes.RemakeOptionScrollBindPet = null;
            if (boxes.TrainingBindPet == trainingBindPet) boxes.TrainingBindPet = null;
            if (boxes.ComposeBindPet == composeBindPet) boxes.ComposeBindPet = null;
            if (boxes.EvolutionBindPet == evolutionBindPet) boxes.EvolutionBindPet = null;
            if (boxes.RemakeOptionBindPet == remakeOptionBindPet) boxes.RemakeOptionBindPet = null;
            if (boxes.LearnEmotion == learnEmotion) boxes.LearnEmotion = null;
            if (boxes.LearnSkill == learnSkill) boxes.LearnSkill = null;
            if (boxes.SummonBindPet == summonBindPet) boxes.SummonBindPet = null;
            if (boxes.UseFunctionItem == useFunctionItem) boxes.UseFunctionItem = null;
            if (boxes.OpenCurrencyOverflowAsk == openCurrencyOverflowAsk) boxes.OpenCurrencyOverflowAsk = null;
            if (boxes.SaveDontAskFuncItem == saveDontAskFuncItem) boxes.SaveDontAskFuncItem = null;
            if (boxes.SaveDontAskCurrencyOverflow == saveDontAskCurrencyOverflow) boxes.SaveDontAskCurrencyOverflow = null;
            if (boxes.ItemLockConfirm == itemLockConfirm) boxes.ItemLockConfirm = null;
            if (boxes.BannerClose == bannerClose) boxes.BannerClose = null;
            if (boxes.AnswerRpsRequest == answerRps) boxes.AnswerRpsRequest = null;
            if (boxes.AnswerCoupleDanceRequest == answerDance) boxes.AnswerCoupleDanceRequest = null;
            if (boxes.FeatureEnabled == featureEnabled) boxes.FeatureEnabled = null;
            if (boxes.DestroyDollItem == destroyDollItem) boxes.DestroyDollItem = null;
            if (boxes.RequestTradeAnswer == tradeAnswer) boxes.RequestTradeAnswer = null;
            if (boxes.TradeIn == tradeIn) boxes.TradeIn = null;
            if (boxes.UseStoreIn == storeIn) boxes.UseStoreIn = null;
            if (boxes.UseStoreOut == storeOut) boxes.UseStoreOut = null;
            if (boxes.SwapStoreIn == swapIn) boxes.SwapStoreIn = null;
            if (boxes.SwapStoreOut == swapOut) boxes.SwapStoreOut = null;
            if (boxes.DestroyStoreItem == destroyStore) boxes.DestroyStoreItem = null;
            if (boxes.ItemCountValid == sellValid) boxes.ItemCountValid = null;
            if (boxes.DropItem == drop) boxes.DropItem = null;
            if (boxes.DestroyItem == destroy) boxes.DestroyItem = null;
            if (boxes.SellItem == sellItem) boxes.SellItem = null;
            if (boxes.SellConfirm == sellConfirm) boxes.SellConfirm = null;
            boundBoxes = null;
        };
    }
    Action unbindBoxAnswers;
    Ms2.Ui.Hud.MessageBoxController boundBoxes;
    Ms2.Net.Packets.InventoryView offlineInventory;

    /// <summary>CUIService::ToggleDialog(0x4e2d): open when closed (vfunc_55), else vfunc_67.</summary>
    void ToggleInventory()
    {
        if (inventory == null || inventory.IsClosed) OpenInventory();
        else inventory.Close();
    }

    /// <summary>
    /// Opens the inventory over the live session's bag (the item packets) or, with no live session, a fixture bag in the
    /// item packet's shape (<see cref="UiFixture.InventoryItems"/>). A live session without its bag yet (before the field
    /// enter) opens nothing. The sort is the client's (its request is sent live); the slot expansion, the bank call, item use
    /// and the dialogs the buttons open are only logged.
    /// </summary>
    Ms2.Ui.Hud.InventoryController itemUseInventory;

    /// <summary>The open inventory controller when one is shown and still bound to the current bag/model, else a
    /// headless wired one for global UseItem callers (CKeyTable::FUN_14142bb10 quick-slot function items,
    /// UIHighlightGameMenu).</summary>
    Ms2.Ui.Hud.InventoryController ActiveInventory()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var view = live != null ? live.Inventory : OfflineInventory();
        if (inventory is { } open && open.IsOpenFor(view, hudModel))
            return open;
        return EnsureItemUseInventory(live, view);
    }

    /// <summary>Global UseItem(item, 0) (@0x140d1bd60, unit_140d1ae30_itemfunctiondispatch.cpp:490) callable before the
    /// inventory window has been opened.</summary>
    bool UseBagItem(Ms2.Ui.Items.Item item) => item != null && (ActiveInventory()?.Use(item) ?? false);

    Ms2.Ui.Hud.InventoryController EnsureItemUseInventory(Ms2Godot.Net.LiveSession live, Ms2.Net.Packets.InventoryView view)
    {
        if (view == null || hudModel == null) return null;
        if (itemUseInventory != null
            && ReferenceEquals(itemUseInventory.View, view)
            && ReferenceEquals(itemUseInventory.BoundModel, hudModel))
            return itemUseInventory;
        itemUseInventory = CreateInventoryController(live, view);
        BindBoxAnswers();
        return itemUseInventory;
    }

    Native.NativeWindowArt bagArt;      // the native bag's pictures and glyphs, kept from its first open for the next ones
    System.Threading.Tasks.Task<Native.NativeWindowArt> bagArtStarted;

    /// <summary>The native bag's pictures are laid out on a worker once the first field is up (or once the option is
    /// set back to it), not at the key press.</summary>
    void PrepareBagArt()
    {
        if (!Settings.OriginalInventory && !bagArtBroken && assets != null)
            bagArtStarted = Native.NativeWindowArt.Start(assets, InventoryController.MovieName, Native.BagCanvas.Ask);
    }

    bool fieldDrawn, tooltipArtAsked;
    int phoneArtIn = 60;      // frames: the phone windows' pictures, the longest work, come behind the others

    /// <summary>The one place that starts the art of the windows nobody has opened yet, each once: from the second frame of the
    /// first field on. The first one is the longest of the session (the whole field appears) and needs the cores itself. A part
    /// of the HUD is not started here: its art is on the screen with that first frame (<see cref="PrepareBuffArt"/>).</summary>
    void PrepareWindowArts()
    {
        if (!fieldDrawn) { fieldDrawn = true; return; }
        if (bagArt == null && bagArtStarted == null) PrepareBagArt();
        if (characterArt == null && characterArtStarted == null) PrepareCharacterArt();
        if (skillArt == null && skillArtStarted == null) PrepareSkillArt();
        if (shopArt == null && shopArtStarted == null) PrepareShopArt();
        if (enchantArt == null && enchantArtStarted == null) PrepareEnchantArt();
        PrepareStoreArt();
        PrepareMailArt();
        PrepareGuildArt();
        PrepareGuildHouseArt();
        PrepareMarketArt();
        PrepareTradeArt();
        PreparePartySearchArt();
        PrepareGroupWindowArt();
        PreparePartyWindowArt();
        PrepareCommunityArt();
        World.NpcTalk.PrepareArt(assets);
        MessageBoxLayer.Instance?.PrepareArt();
        if (phoneArtIn > 0 && --phoneArtIn == 0) PhoneUi.Prepare(assets, GetWindow());
        if (!tooltipArtAsked) { tooltipArtAsked = true; TooltipLayer.Instance?.PrepareItems(); }
    }

    bool bagArtBroken;      // the player's UI packs lack a part of the native bag

    /// <summary>The native bag's art; null when the movie's window is to open, because the player chose it or because their UI
    /// packs (own or damaged ones) lack something the native window draws.</summary>
    Native.NativeWindowArt BagArt()
    {
        if (Settings.OriginalInventory || bagArtBroken) return null;
        try { bagArt ??= Native.NativeWindowArt.Finish(bagArtStarted, assets, InventoryController.MovieName, Native.BagCanvas.Ask); }
        catch (Exception e) { RefuseBagArt(e.Message); }
        bagArtStarted = null;
        if (bagArt?.Pictures.Broken is { } what) RefuseBagArt(what);
        return bagArt;
    }

    void RefuseBagArt(string what)
    {
        GD.PushWarning($"inventory: the original window opens, the UI packs lack a part of the new one ({what})");
        bagArt?.EndReads();
        bagArt = null;
        bagArtBroken = true;
    }

    void OpenInventory()
    {
        if (!GuideRefusesOpen("InventoryDialog")) ShowInventory();
    }

    void ShowInventory()
    {
        DropPhoneBag();
        if (inventoryMovie != null) { inventoryMovie.Host.Unload(); inventoryMovie.QueueFree(); inventoryMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var view = live != null ? live.Inventory : OfflineInventory();
        if (view == null) { GD.Print("inventory: the live session has no bag yet"); return; }
        var c = CreateInventoryController(live, view);
        // they cover the screen and sell from the bag inside them
        if (PhoneShop is { } goods) { ShowShopBag(c, goods); return; }
        if (PhoneMarket is { } market) { ShowShopBag(c, market); return; }
        if (PhoneTrade is { } offers) { ShowShopBag(c, offers); return; }
        BindBoxAnswers();
        if (PhoneBagSet() is { } phone) { ShowPhoneBag(c, phone); return; }
        // the window the player chose, read at each open: the movie, or the same controller in the window drawn without one
        var art = BagArt();
        var native = art == null ? null : new Ms2.Ui.Hud.BagWindowHost(c);
        if (native != null) PadQuickSlots(native, c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native != null)
        {
            m.View.ShowNative(new Native.BagCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseBagArt(what);
                if (inventoryMovie != m || !IsInsideTree()) return;
                var place = c.RestPosition();
                ShowInventory();
                inventory.TakePlace(place);
            }));
        }
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (inventoryMovie == m) inventoryMovie = null;
            gameMenu?.OnDialogClosed(0x4e2d);
        };
        inventory = c; inventoryMovie = m;
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4e2d);
    }

    Ms2.Ui.Hud.InventoryController CreateInventoryController(Ms2Godot.Net.LiveSession live, Ms2.Net.Packets.InventoryView view)
    {
        // the hover compares with the own character's equipment (MyPC); Shift is CUIService m_n128 (either Shift key)
        var me = live != null ? live.Me : OfflineMe();
        Func<long> now = () => live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var c = new Ms2.Ui.Hud.InventoryController
        {
            BoundModel = hudModel,
            View = view,
            BaseSlots = Ms2Godot.Net.BagSlotTable.Load(assets.Packs),
            MaxSlots = Ms2Godot.Net.BagSlotTable.LoadMax(assets.Packs),
            Wearer = () => me?.ToPcInfo(now()),
            LocalPlayerDead = () => me.Dead,              // PCBase::IsDead (FieldAddUser, UserState 12 / DeadUser, Revival)
            FloorBelow = FloorBelowPlayer,
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            SlotWorld = QuickSlotWorld,
            FunctionShutdown = id => Ms2Godot.Net.LiveSession.Instance?.ShutdownItems.IsFunctionShutdown(id) == true,
            SurvivalRefused = SurvivalItemRefused,
            MergeShutdown = () => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(0x39) == true,   // uiinventorydialog.cpp:922
            OpenBoxShutdown = () => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(Ms2.Ui.Hud.InventoryController.OpenBoxShutdownContent) == true,   // itemfunctiondispatch.cpp:694
            LinkItem = LinkFromBag,                       // InvenSlot::vfunc_15: Shift+click links the item into the chat input
            // the GMS2 client's tab list puts survival first on a mapType 15/16 field (@0x140d87010); the KMS2 client has no such tab
            Gms2SurvivalField = Ms2.Ui.LobbyFeatures.LocaleOf(assets.Packs) == "NA" ? () => CurrentFieldMapType() is 15 or 16 : null,
            // the GMS2 client's tab list numbers its tabs as the GMS2 wire (@0x140d87010); the guide's inventoryTab values use them
            Gms2TabIds = Ms2.Ui.LobbyFeatures.LocaleOf(assets.Packs) == "NA",
            ExtendedTabs = () => Ms2Godot.Net.LiveSession.ExtendedTabs,   // the extended server dialect's instrument and score tabs
            AlignMode = () => Ms2Godot.Net.LiveSession.Instance?.InventoryAlignMode ?? 0,
            PlayingScoreUid = PlayingScoreUid,       // the destroy and trade checks (invenslot.cpp:1428, :1697)
        };
        c.ToggleDialog += id =>
        {
            if (id == ItemLockDialogController.UiId) ToggleItemLock();
            else if (id == ItemBreakDialogController.UiId) ToggleItemBreak(false);
            else if (id == ItemEnchantDialogController.UiId) OpenItemEnchant();
            else if (id == EnchantSelectDialogController.UiId) ToggleEnchantSelect();    // OnClickItemEnchant (uiinventorydialog.cpp:1293)
            else if (id == ItemSocketSystemDialogController.UiId) ToggleItemSocketSystem();
            else GD.Print($"inventory: dialog 0x{id:x} is not in this HUD");
        };
        c.OpenDialogMode += (id, mode) =>
        {
            if (id == ItemGetOptionDialogController.UiId) OpenItemGetOption(mode);
            else GD.Print($"inventory: dialog 0x{id:x} is not in this HUD");
        };
        c.TalkRefused = () => Ms2Godot.Net.LiveSession.Instance?.SelfInBattle ?? false;   // MyPC::vfunc_65: the battle stance
        c.Button += name =>
        {
            switch (name.ToLowerInvariant())   // the movie's spelling (onClickUnlimitedEnchant); the client compares with _stricmp
            {
                case "onclickunlimitedenchant": InventoryUnlimitedEnchant(); break;
                case "onclickitemenchanttransform": InventoryEnchantTransform(); break;
                case "onclickitemmerge": InventoryItemMerge(); break;
                case "onclickitemremakeoption": InventoryItemRemake(); break;
                default: GD.Print($"inventory: {name} is not sent (display only)"); break;
            }
        };
        c.Bank = BagBank();
        if (!string.IsNullOrEmpty(TestHooks.Env(Hook.LIVE_COMBAT_STEP))) c.Diag += text => GD.Print($"inventory: {text}");
        c.SystemNotice += SystemNotice;
        c.NoticeText += SystemNoticeText;                // FUN_141275260(id, 1, 1): the item merge shutdown, the forced talk, the function shutdown
        // the trade path (InvenSlot::TryAddToTrade): the open trade dialog heads the right-click dialogs (DAT_143af2258)
        c.Trade = () => TradeOpen ? trade.Book : null;
        c.Shop = () => ShopOpen ? shop : null;
        c.InstrumentDialog = () => InstrumentOpen ? instrumentDialog : null;
        c.ExtractionDrop = uid => { if (ItemExtractionScrollOpen) itemExtractionScroll.Drop(uid); };
        c.HoldsCubeLift = () => Ms2Godot.Net.LiveSession.Instance?.CubeCraft.Current is { HoldsLift: true };
        c.ConfirmCubePlacement = () => Ms2Godot.Net.LiveSession.Instance?.ConfirmPlacement();
        c.BankAllowed = item => store?.Storable(item) ?? true;       // the open bank heads the right-click dialogs (0x4e47)
        c.BankDeposit = item => store?.DepositFromInventory(item);
        c.FittingDollEquip = item => fittingDoll?.EquipFromInventory(item);
        c.FittingDollCanEquip = item => fittingDoll?.CanEquipFromInventory(item) ?? false;   // FUN_14140d350
        // UIDialogEventDispatcher's listeners: the fitting doll and the character window light the slots the item fits
        c.ItemDragStarted += item => { fittingDoll?.OnInventoryDragStart(item); myInfo?.OnInventoryDragStart(item); };
        c.ItemDragEnded += () => { fittingDoll?.OnInventoryDragEnd(); myInfo?.OnInventoryDragEnd(); };
        c.LockSelect = item => itemLock?.SelectFromInventory(item);
        c.RevertCheck = item => itemRevert?.CheckItem(item) ?? 0;
        c.RevertSelect = item => itemRevert?.UseFromInventory(item);
        c.RevertOpen = OpenItemRevert;
        c.BlackMarketRegisterPageSelected = () => BlackMarketOpen && blackMarket.IsRegisterPageSelected;
        c.BlackMarketRegister = (item, slot) => { if (BlackMarketOpen) blackMarket.RegisterFromBag(item, slot); };
        c.UseItemSkill = item => CastItemSkill(item);
        // invenslot.cpp:859-866: an item with a shop id asks the server for its system shop (the answer opens it, HudScene.Shop.cs)
        if (live != null)
        {
            c.SendItemShop = request => { liveShop ??= CreateShopController(live); live.SendShop(request); };
            c.UsePet = (item, confirmed, binds) => live.UsePetItem(item.Uid, confirmed, binds);   // MyPC::FUN_14152aa90
            c.CanOpenShop = () => !GuideRefusesOpen("ShopDialog");
            c.CloseShop = () => { if (ShopOpen) shop.RequestClose(); };   // RequestCloseDialog(0x4e3b): vfunc_67 only
            // the own player's PC bang grade, premium time, wedding state and character id: the item requirements (invenslot.cpp:2090-2120)
            c.UsePc = live.OwnItemUsePc;
        }
        // Unk_Inventory::SendEmotion: the own skill system's emotions, Emote mode 1
        c.Emotions = live?.Emotions;
        c.SendEmoteLearn = req => { if (live == null || !live.SendEmote(req)) GD.Print($"inventory: emotion learn of item {req.ItemUid} not sent (offline)"); };
        // the super chat item use (@0x140d20350): SendOp::SuperWorldChat u8 0, the item id; the answer selects it
        c.SelectSuperChat = id => { if (live != null) live.SendSuperWorldChat(Ms2.Net.Packets.SuperWorldChatRequest.Select(id)); else GD.Print($"inventory: super chat item {id} not sent (offline)"); };   // perf-ok: the packet factory, not LINQ
        // the skill book item (GMS2 subtype 8): the job system's check and RequestSkill (Job mode 7)
        c.JobGroup = () => EnsureSlotJobs().JobGroupId;
        c.SkillLearned = id => EnsureSlotJobs().IsLearned(id);
        c.PlayerItemUse = () => itemUse;
        c.SendSkillLearn = req =>
            {
                if (live == null || !live.SendSkillBook(req)) GD.Print($"inventory: skill book learn of item {req.ItemUid} not sent (offline)");
                else GD.Print($"inventory: skill book learn sent: Job mode 7 job {req.Job} item uid {req.ItemUid} skill {req.SkillId} level {req.Level}");
            };
        c.OpenSelectBox = OpenSelectItemBox;
        c.OpenGachaBox = OpenGachaBoxDialog;
        c.OpenLulluBox = OpenLulluBoxDialog;
        c.OpenPetExtraction = OpenPetExtraction;
        c.OpenInteriorBuild = OpenInteriorBuild;
        c.OpenPetBox = OpenPetBoxDialog;
        c.OpenPetTraining = OpenPetTraining;
        c.OpenExchangeScroll = OpenItemExchangeScroll;
        c.OpenExtractionScroll = OpenItemExtractionScroll;
        // CUIService::IsDialogOpen of the ported item use dialogs
        c.IsDialogOpen = id => id == ItemGachaBoxDialogController.UiId ? GachaBoxOpen : id == EnchantScrollDialogController.UiId ? EnchantScrollOpen : id == ItemLulluBoxDialogController.UiId ? LulluBoxOpen : id == PetExtractionScrollDialogController.UiId ? PetExtractionOpen : id == ItemPetBoxDialogController.UiId ? PetBoxOpen : id == ItemPetTrainingDialogController.UiId ? PetTrainingOpen : id == PetSystemDialogController.UiId ? PetSystemOpen : id == OtherPetSystemDialogController.UiId ? OtherPetOpen : id == ItemSocketScrollDialogController.UiId ? ItemSocketScrollOpen : id == ItemRepackingScrollDialogController.UiId ? ItemRepackingScrollOpen : id == ItemExchangeScrollDialogController.UiId ? ItemExchangeScrollOpen : id == ItemExtractionScrollDialogController.UiId ? ItemExtractionScrollOpen : id == UnlimitedEnchantDialogController.UiId ? UnlimitedEnchantOpen : id == ItemEnchantTransformDialogController.UiId ? EnchantTransformOpen : (id == EnchantSelectDialogController.UiId && EnchantSelectOpen) || (id == ItemBillboardDialogController.UiId && ItemBillboardOpen) || (id == PlayInstrumentDialogController.UiId && InstrumentOpen) || (id == WriteMusicDialogController.UiId && WriteMusicOpen) || (id == MusicConcertDialogController.UiId && ConcertOpen) || (id == InteriorBuildDialogController.UiId && InteriorBuildOpen) || (id == InventoryController.BlueprintCreateDialogId && blueprintCreate is { IsClosed: false });
        c.OpenBillboard = OpenItemBillboardInstall;
        c.CanOpenInstrument = item => CanOpenInstrument(c, item);
        c.OpenInstrument = OpenInstrumentItem;
        c.OpenMusicScore = OpenMusicScoreItem;
        c.OpenUgcItemEdit = item => OpenUgcItemEdit(item);   // invenslot.cpp:788-795: SetEditItem + OpenDialog(0x4e69) when closed
        // OpenDungeonItemBox (@0x140d24e70): DungeonRoomTable::GetRoom, then the record of the room's reward room
        c.DungeonRewardCount = roomId =>
        {
            if (live == null || hudModel.Tables.DungeonRooms?.GetRoom(roomId) is not { } room) return null;
            var book = live.DungeonRecords;
            book.Rooms ??= hudModel.Tables.DungeonRooms;
            var record = book.GetRecord(room.RewardRoomId);
            return (book.BonusRewardCountNow(record), book.MaxCount(record));
        };
        // OpenCoupleEffectBox's name check (FUN_140225210: CheckCharacterName, long form) and the box's error line
        c.CoupleNameError = name =>
            (partyNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language)).CheckCharacterName(name, out var msg, false) == 0 ? null : msg;
        c.UpdateBoxError = text => MessageBoxQueue.Layer?.UpdateErrorMessage(text);
        // FUN_14199b4e0: the item rename's name check (FUN_140225630, bounded by UgcNameLengthMin / UgcNameLengthMax) and its NameChange send
        c.ItemNameError = name =>
            (partyNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language))
                .CheckItemName(name, hudModel.Tables.UgcNameLengthMin, hudModel.Tables.UgcNameLengthMax, out var msg) == 0 ? null : msg ?? "";
        if (live != null) c.SendItemRename = live.SendItemRename;
        c.BlueprintOpenAnswer = (answer, uid) => liveHome?.Bill.OnBlueprintOpenBox(answer, uid) ?? true;   // FUN_140ee8000
        c.OpenBlueprintCreate = uid => OpenBlueprintCreate(uid);                                             // BlueprintImport uid-0 (0x4f7b)
        c.DontAskOpenBoxTime = () => GameOptions.Etc.LastCheckDontAskOpenBoxMessage;
        c.SaveDontAskOpenBoxTime = t => { GameOptions.Etc.LastCheckDontAskOpenBoxMessage = t; GameOptions.SaveCharacterSettings(); };
        c.DontAskCurrencyOverflowTime = () => GameOptions.Etc.LastCheckDontAskCurrencyOverflow;
        c.SaveDontAskCurrencyOverflowTime = t => { GameOptions.Etc.LastCheckDontAskCurrencyOverflow = t; GameOptions.SaveCharacterSettings(); };
        c.SelectBoxOpen = () => SelectItemBoxOpen;
        c.OpenMultiBox = OpenItemMultiOpen;
        c.RecallGuild = item => Ms2Godot.Net.LiveSession.Instance?.RecallGuild(item.Uid) ?? false;   // RecallGuild @0x140d226b0
        c.RecallWedding = item => Ms2Godot.Net.LiveSession.Instance?.RecallWedding(item.Uid) ?? false;   // RecallWedding @0x140d228e0
        c.CashCallUse = (function, uid) => Ms2Godot.Net.LiveSession.Instance?.CashCallItemUse(function, uid) ?? false;   // CallMedic, CallBlackMarket, OpenBank
        c.CallAirTaxi = () => { if (!WorldMapOpen) OpenWorldMap(); };   // CallAirTaxi @0x140d24e10: the world map 0x4e42 opens when closed
        c.LockSlotDropped = (uid, mine) => itemLock?.DroppedOnInventory(uid, mine);
        // the pet window's bag: use mode 14 (invenslot.cpp:2020), its right click (:1056) and a pet bag slot dropped here (:1261)
        c.PetBagSlots = () => Ms2Godot.Net.LiveSession.Instance?.Pets.Inventory.SlotCount ?? 0;
        c.PetBagPut = item => { if (PetSystemOpen) petSystem.PutFromInventory(item); };
        c.PetSlotDropped = (uid, to) => { if (PetSystemOpen) petSystem.PetSlotDroppedOnInventory(uid, to); };
        c.LockDialogOpen = () => ItemLockOpen;                       // UpdateButtonState: pLock->vfunc_55() == 0
        c.BreakDialogOpen = () => ItemBreakOpen && itemBreak.Id == ItemBreakDialogController.UiId;
        c.DonationDialogOpen = () => ItemBreakOpen && itemBreak.Id == ItemBreakDialogController.DonationUiId;
        c.BreakCanBreak = item => itemBreak?.Mgr?.CanBreakItem(item) ?? false;
        c.BreakAdd = item => itemBreak?.AddFromInventory(item);
        c.BreakCanAdd = item => itemBreak?.Mgr?.CanAddItem(item) ?? false;                    // the seal's CItemBreakManager::CanAddItem
        c.LockCanAdd = item => live?.LockBook.CanAdd(item.Record) ?? false;                   // the seal's CItemLockManager::CanAddItem
        c.BreakSlotDropped = (uid, mine) => itemBreak?.DroppedOnInventory(uid, mine);
        c.ItemSound += item => PlayItemSound(item?.Data);
        c.DestroySound += PlayDestroySound;
        // an item dragged off the bag (InvenSlot::vfunc_17 / vfunc_26) and the bag expand (RequestExpandSlots)
        c.CursorOverUi = () => As3View.AnyMouseOverUi(GetViewport());
        c.IsSummoned = uid => live?.Me?.Pet is { } pet && pet.Uid == uid;
        c.RideMaidUid = () => live?.Me?.Pet?.Uid ?? 0;                                            // PCBase::GetMaidUid (pcbase.cpp:3254)
        c.CharacterId = () => live?.CharacterId ?? 0;
        c.ItemUseError = item => itemUse?.Error(item) ?? 0;
        c.OpenDialog = id => { if (id == VipDialogController.UiId) OpenVip(); else GD.Print($"inventory: dialog 0x{id:x} is not in this HUD"); };
        c.FieldIsTutorial = FieldHasTutorial;
        c.SetCursor = t => MouseCursorLayer.Cursor?.ChangeType(t);                                // GetMouseCursor(6)->ChangeType
        c.AddToQuickSlot = item => playerInfo?.AddItemFromBag(item);                           // InvenSlot::vfunc_14 case 7
        c.FindMyInfoDialog = () => myInfo is { IsClosed: false } ? myInfo : null;                // case 12: FindMyInfoDialog(0x2711)
        c.IsQuestRewarded = id => live?.Quests.Get(id)?.State == 2;
        if (live != null) { WireQuestItems(c, live); WireOpenMassive(c, live); }
        c.IsGuildMaster = () => hudModel.HasLocalPlayer && live?.Guilds is { } g && g.IsMaster(hudModel.Player.Name);
        c.GmLevel = () => ChatLog?.GmLevel() ?? 0;
        c.WeddingState = () => live?.Wedding.Proxy?.State ?? 0;           // ChangeGender: WeddingProxy m_nState
        c.CurrentFieldId = () => live?.FieldId ?? 0;                        // FestivalEvent: the fieldID list
        c.GameEventEnabled = name => live?.EventStates.IsEnabled(name) == true;        // GameEventManagerCli::IsEnabled
        c.FestivalUseTypes = () => live?.Festivals.All.Select(f => f.UseType) ?? Enumerable.Empty<int>();   // perf-ok: runs on a festival item use only
        c.ToggleFishing = rod => live?.ToggleFishing(rod);     // the FishingRod item function (unit_140d1ae30_itemfunctiondispatch.cpp:1326)
        c.CheckCreateReactor = live == null ? null : live.CheckCreateReactor;   // CreateReactor @0x140d1ef50 (CanCreateReactor @0x140b7a330)
        c.FlushSync = () => { if (player != null && IsInstanceValid(player)) player.FlushStateSync(); };   // MyPC::FUN_14152e0c0
        c.WarningSound += key => FieldAudio.Instance?.PlayUi(key);     // PlaySystemSound(s_warningGender)
        c.MeratBalance = () => Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player);
        c.MeretPurchase = LackMeratAsk;   // RequestExpandSlots' meret purchase dialog: CUIService::FUN_141add1f0 (uiservice.cpp:1101, ShowLackMeratAsk)
        return c;
    }

    Ms2.Ui.Skills.JobSystem slotJobs;
    object slotJobsBook;
    int slotJobsSubJob;
    Ms2.Ui.Hud.MainPlayerInfoController playerInfo;
    Ms2.Ui.Skills.SlotWorld slotRefreshWorld;
    Ms2.Ui.Skills.SlotWorldStamp slotRefreshStamp;
    long quickSlotRefreshCount;
    double quickSlotRefreshUsTotal, quickSlotRefreshMaxUs;

    /// <summary>Cached <see cref="Ms2.Ui.Skills.SlotWorld"/> for quickslot refreshes: built once per field/book/job/worn
    /// change (<see cref="Ms2.Ui.Skills.SlotWorldStamp"/>) and updated in-place for mutable stats so flushing on every
    /// dirty frame allocates 0 B.</summary>
    Ms2.Ui.Skills.SlotWorld RefreshSlotWorld()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var jobs = EnsureSlotJobs();
        int? fieldId = live?.FieldId;
        var worn = (live != null ? live.Me : OfflineMe())?.Equips;
        if (slotRefreshStamp.Take(live?.SkillBook, hudModel.Player.SubJob, fieldId, worn)
            || slotRefreshWorld == null || !ReferenceEquals(slotRefreshWorld.Jobs, jobs) || slotField == null)
        {
            slotRefreshWorld = QuickSlotWorld();
            return slotRefreshWorld;
        }
        var p = hudModel.Player;
        slotRefreshWorld.HasPc = hudModel.HasLocalPlayer;
        slotRefreshWorld.Level = p.Level;
        slotRefreshWorld.Hp = p.HpCur;
        slotRefreshWorld.Sp = p.SpCur;
        slotRefreshWorld.Ep = p.EpCur;
        slotRefreshWorld.Meso = p.Mesos;
        slotRefreshWorld.MaxHp = p.HpMax;
        slotRefreshWorld.MaxSp = p.SpMax;
        slotRefreshWorld.MaxEp = p.EpMax;
        slotRefreshWorld.Inventory = live != null ? live.Items.All : (OfflineInventory() != null ? offlineBook.All : Array.Empty<Ms2.Net.Packets.EquipItem>());
        slotRefreshWorld.SkillSetActive = hudModel.SkillSets.Current != null;
        slotRefreshWorld.GmLevel = ChatLog?.GmLevel() ?? 0;
        slotRefreshWorld.BuffSkillMask = ownBuffs?.SkillUseDisableMask ?? 0;
        Ms2.Ui.Skills.SkillCast.OwnDead(slotRefreshWorld, live?.Me);
        SetSlotWorldRide(slotRefreshWorld);
        SlotWorldLive(slotRefreshWorld, live);
        return slotRefreshWorld;
    }

    /// <summary>Flushes queued quickslot refreshes on the next dirty frame and records timing stats (0 B).</summary>
    void FlushQuickSlotsTimed()
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        playerInfo.FlushSlotRefresh();
        double us = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1e6 / System.Diagnostics.Stopwatch.Frequency;
        quickSlotRefreshCount++;
        quickSlotRefreshUsTotal += us;
        if (us > quickSlotRefreshMaxUs) quickSlotRefreshMaxUs = us;
        quickSlotFeedbackOverlay?.RecordQuickSlotRefresh(us);
    }
    /// <summary>The local player's AdditionalCliList (its buff strip part).</summary>
    Ms2.Ui.Skills.AdditionalBuffList ownBuffs;
    Action unwatchBuffs;

    /// <summary>
    /// The local player's buffs onto the main player info panel (AddBuffUI / UpdateBuffUI / RemoveBuffUI): live, the session's
    /// own FieldAddUser list and OnBuff packets on the server tick; offline, <see cref="StubHudData.Buffs"/> on the local tick.
    /// </summary>
    void SyncOwnCustomBuffs()
    {
        if (playerInfo == null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (live.Invincible.Active) playerInfo.InvincibleBuff(0, live.Invincible.TimerId, live.InvincibleBuffEnd);
        if (live.Me.RevivalEndTick != 0) playerInfo.RevivalPenaltyBuff(live.Me.RevivalEndTick);
        if (live.Me.DungeonExpire != 0) playerInfo.DungeonExpireBuff(live.Me.DungeonExpire, live.ServerTime, live.ServerTick);
    }

    void OwnBuffs()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        ownBuffs = new Ms2.Ui.Skills.AdditionalBuffList(hudModel.Tables.Additional.GetLevel) { Strip = playerInfo };
        playerInfo.IsUpperTargetId = ownBuffs.IsUpperTargetId;
        if (live == null)
        {
            ownBuffs.ServerTick = () => (uint)System.Environment.TickCount64;
            ownBuffs.UpperTargetId = data.ObjectId;
            foreach (var b in data.Buffs) ownBuffs.Apply(b);
            return;
        }
        ownBuffs.ServerTick = () => live.GameSession is { } gs ? unchecked((uint)gs.ServerTick) : 0;
        ownBuffs.OwnerIsMyPc = true;
        ownBuffs.SkillSets = live.OwnBuffSkillSets;   // the effects' skillSetID on the quick slots
        ownBuffs.Balloon = () => Ms2Godot.Net.LiveBuffBalloons.Live?.Of(live.SelfObjectId);   // PC::vfunc_84 of the own PC
        ownBuffs.ShieldBar = () => Ms2Godot.Net.LiveShieldBars.Live?.Of(live.SelfObjectId);   // MyPC::vfunc_81
        ownBuffs.Stances = hudModel.Tables.Stances;
        ownBuffs.StanceBar = () => StanceBar;   // Unk_AcFindUI(20378)
        ownBuffs.OwnerDead = () => live.OwnPlayer is { } own && IsInstanceValid(own) && own.DeadFlag;
        ownBuffs.Effects = live.BuffEffects;    // the start, keep, stop and invoke effects on the own PC
        ownBuffs.Body = live.OwnBuffBody;       // its alpha, hide reason 3 and name tag
        // PCBase::GetCurrentSkillId (pcbase.cpp:2934): the own cast's skill while the state is StateSkill, else 0
        ownBuffs.CurrentSkillId = () => OwnCurStateId() == OwnPcState.StateSkill && ownCast?.Skill is { } cs ? cs.Id : 0u;
        live.OwnBuffList = ownBuffs;
        var buffs = ownBuffs;
        live.Cooltimes.GroupReduceRate = g => buffs.ReduceSkillGroupCooltime(g);   // FUN_1417664e0, skillslot.cpp:2279
        // skillslot.cpp:2290-2291: the skill stat options 0x3ea (count, flat) and 0x3e9 (rate) of the own buffs
        live.Cooltimes.FlatReduce = id => buffs.SkillInvokeOption(0x3ea, id, live.SkillRows?.Invoke(id)?.GroupIds ?? 0, out _);
        live.Cooltimes.RateReduce = id =>
        {
            buffs.SkillInvokeOption(0x3e9, id, live.SkillRows?.Invoke(id)?.GroupIds ?? 0, out var rate);
            return rate;
        };
        // the worn part kept like m_abilities (rebuilt when FUN_1411e76c0 finds the equipment dirty, equipment.cpp:2922):
        // on an equipment list or level change; DAT_143aea120 on each own put-on / put-off call (MyPC::vfunc_127 /
        // vfunc_128, mypc.cpp:4892, :4905); the cast sample is in Cast
        Action onEquip = RefreshOwnWorn;
        Action onMe = () => { if (live.Me.Equips != ownWornEquips || (live.Me.User?.Level ?? 0) != ownWornLevel) RefreshOwnWorn(); };
        Action onPutOnOrOff = SampleAbilityRate;
        live.Me.EquipChanged += onEquip;
        live.Me.Changed += onMe;
        // the pet item and its field pet come and go with OnPetSummoned / OnPetUnsummoned (CEquipment::FUN_1411e7660,
        // petmanager.cpp:800, :826), which take the worn part again
        Action onPet = () => { RefreshOwnWorn(); SampleAbilityRate(); };
        live.Me.PetChanged += onPet;
        live.Me.PutOnOrOff += onPutOnOrOff;
        // CSceneStateGame::OnJob mode 2 clears the PC's skill tier levels (scenestategame.cpp:7481); the next frame's update
        // takes them again for the new job group
        Action<int> onJobTiers = mode => { if (mode == 2) hudModel.SkillTiers.Clear(); };
        live.SkillBookChanged += onJobTiers;
        RefreshOwnWorn();
        SampleAbilityRate();
        // the hit reaction's CEquipment::GetAbilityTotal(0x27) (FUN_1411e0f90, equipment.cpp:705) and the buffs' part of
        // AdditionalCliList::GetSuperArmor (additionalcli_2.cpp:599)
        live.OwnPushResistLevel = () => Ms2.Ui.Items.WornEquipment.AbilityTotal(ownWornPushResist, 0x27, buffs, live.HotTimes,
            (live.Me.User?.PcBangGrade ?? 0) > 0);
        live.OwnBuffSuperArmor = buffs.SuperArmor;
        // the mount's RunX speed (Ridee::GetRideSpeed, ridee.cpp:1021-1024): GetAbilityRate(0xae) or (0xa5) on each call, and the
        // own speed on water (PC::vfunc_95, pc.cpp:2589-2595): GetAbilityRate(3)
        live.OwnAbilityRate = type => Ms2.Ui.Items.WornEquipment.AbilityRate(Ms2.Ui.Items.WornEquipment.AbilityTotal(
            OwnWorn(type), type, buffs, live.HotTimes, (live.Me.User?.PcBangGrade ?? 0) > 0));
        live.OwnEventBuff = buffs.HasEnabledWithEventBuffType;   // the swimming mount's RunX (Ridee::FUN_1417075e0)
        live.OwnBuffStun = () => buffs.StunEntry(true);          // AdditionalCliList::FUN_1409713b0's stun, each frame
        Ms2.Ui.InputBlock.OwnStunned = () => buffs.IsStunned;   // FUN_1409709b0 in Unk_PCMove::FUN_141683ef0 (unit_141682f80.cpp:509)
        Ms2.Ui.InputBlock.RideeStunned = () => live.OwnRideeStunned;   // the mount's own list's (LiveSession.HelperBuffs)
        Ms2.Ui.InputBlock.GuideStunned = () => live.OwnGuideStunned;   // the construction guide's own list's
        Ms2.Ui.ConfusionMove.Own = () => buffs.ConfusionMove;   // FUN_140970a40 in Unk_PCMove's move reads (unit_141682f80.cpp:347)
        Player.OwnFixedZRotation = () => buffs.FixedZRotation;  // PCBase::vfunc_21's TryGetFixedZRotation (pcbase.cpp:930-936)
        Action<Ms2.Net.Packets.BuffPacket> onBuff = b =>
        {
            ownBuffs.UpperTargetId = live.UpperTargetId;
            if (b == null) ownBuffs.ClearAll();
            else
            {
                var before = ownBuffs.Find(b.Key);
                ownBuffs.Apply(b);
                var after = ownBuffs.Find(b.Key);
                OwnBuffToMyInfo(b, before, after);
                live.OwnBuffChanged(b.Mode, before, after, id => hudModel.Tables.Additional?.GetLevel(id, 1)?.EventBuffType ?? 0);
            }
            // AdditionalCliList::FUN_140972a00 refreshes the equipment after each sum (CEquipment::FUN_1411e7660,
            // additionalcli_2.cpp:1111-1112): of the buffs' terms only the disabled item slot is in the kept worn sums
            if (ownBuffs.ItemSlotDisable != ownWornSlotDisable) { RefreshOwnWorn(); SampleAbilityRate(); }
        };
        foreach (var b in live.TakeBuffs()) onBuff(b);
        live.BuffReceived += onBuff;
        // PC::FUN_141661370's custom buff icon of the invincible time (pc.cpp:3388-3406); initial sync runs once playerInfoMovie binds Model
        playerInfo.OwnBuffs = ownBuffs;
        playerInfo.Invincible = live.Invincible;
        playerInfo.LocalObjectId = () => live.SelfObjectId;
        Action<int, int, int> onInvincibleBuff = playerInfo.InvincibleBuff;
        live.InvincibleBuffChanged += onInvincibleBuff;
        // PC::FUN_1416619d0's revival penalty icon (pc.cpp:2021-2030); initial sync runs once playerInfoMovie binds Model
        Action<uint> onRevivalEnd = playerInfo.RevivalPenaltyBuff;
        live.Me.RevivalEndTickSet += onRevivalEnd;
        // CMyCharacter::SetExpireAndUpdateTimer's timer icon (notifydebugstate.cpp:166-183)
        Action<long> onDungeonExpire = v => playerInfo.DungeonExpireBuff(v, live.ServerTime, live.ServerTick);
        live.Me.DungeonExpireSet += onDungeonExpire;
        unwatchBuffs = () =>
        {
            live.BuffReceived -= onBuff;
            live.InvincibleBuffChanged -= onInvincibleBuff;
            live.Me.RevivalEndTickSet -= onRevivalEnd;
            live.Me.DungeonExpireSet -= onDungeonExpire;
            live.Me.EquipChanged -= onEquip;
            live.Me.Changed -= onMe;
            live.Me.PetChanged -= onPet;
            live.Me.PutOnOrOff -= onPutOnOrOff;
            live.SkillBookChanged -= onJobTiers;
            live.OwnPushResistLevel = () => 0;
            live.OwnBuffSuperArmor = _ => 0;
            live.OwnBuffStun = () => null;
            Ms2.Ui.InputBlock.OwnStunned = () => false;
            Ms2.Ui.InputBlock.RideeStunned = () => false;
            Ms2.Ui.InputBlock.GuideStunned = () => false;
            Ms2.Ui.ConfusionMove.Own = () => false;
            Player.OwnFixedZRotation = () => 0f;
            live.OwnAbilityRate = _ => 0f;
            live.OwnEventBuff = _ => false;
            // the list goes with the HUD: its keep effects are removed (ClearAll), the panel is not touched
            if (live.OwnBuffList == buffs) live.OwnBuffList = null;
            buffs.Strip = null;
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: own buff list cleared by the HUD teardown, {buffs.Buffs.Count} held");
            buffs.ClearAll();
        };
    }

    /// <summary>The kept worn part of the 14 skill tier abilities (0x4d-0x5a), by ability - 0x4d.</summary>
    readonly int[] ownWornTiers = new int[Ms2.Ui.Skills.SkillTierOptionTable.LastAbility - Ms2.Ui.Skills.SkillTierOptionTable.FirstAbility + 1];
    readonly Ms2.Ui.Skills.SkillTierTick skillTierTick = new();

    /// <summary>
    /// PC::Update's CSkillTierOptionManager::Update (pc.cpp:4469-4473), each frame: the own tier abilities' totals
    /// (PC::FUN_141662980: CEquipment::GetAbilityTotal of a plain-number ability) give the skill tier levels; a change sends
    /// status 0xe (MyPC), which the open skill book takes (<see cref="Ms2.Ui.Hud.SkillBookTreeController.OnSkillTierChanged"/>).
    /// </summary>
    void TickSkillTiers()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (ownBuffs == null || live == null) return;
        // the totals are read again only when an input changed (Ms2.Ui.Skills.SkillTierTick)
        if (skillTierTick.Tick(hudModel.SkillTiers, hudModel.Tables.SkillTiers, hudModel.Tables.ItemOptions, ownWornTiers, ownBuffs,
                live.HotTimes, (live.Me.User?.PcBangGrade ?? 0) > 0, hudModel.Player.JobGroup))
            hudModel.Notify(Ms2.Ui.StatusEvent.SkillTier);
    }

    int ownWornCooldown, ownWornPushResist, ownWornLevel, ownWeaponMaterial;
    Dictionary<int, int> ownWornAbilities;

    /// <summary>The kept worn part of any ability <see cref="Ms2Godot.Net.LiveSession.OwnAbilityRate"/> reads (CEquipment::m_abilities),
    /// 0 when none is worn.</summary>
    int OwnWorn(int type) => ownWornAbilities != null && ownWornAbilities.TryGetValue(type, out int v) ? v : 0;
    object ownWornEquips;
    int ownWornSlotDisable;     // the own buffs' itemSlotDisable the kept worn sums were taken with

    /// <summary>
    /// The worn RH weapon's attackMaterial (the own magics' hit sounds) and the worn items' "skillCooldown" (0x23), push resistance (0x27), ride speed (0xae, 0xa5), swim speed (3) and revival fee reduction (0x42, 0xa4) parts of m_abilities (CEquipment::FUN_1411e76c0, equipment.cpp:2922), taken
    /// again only when the equipment lists, the level or the summoned pet change. STILL-OPEN: FUN_1411e76c0 also rebuilds when a worn item
    /// expires; an item expiring while worn keeps its part here until the next change.
    /// </summary>
    void RefreshOwnWorn()
    {
        padFocus.Renew();   // a tooltip compares with what is worn, and what was taken off had none while it was
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        long now = live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var t = hudModel.Tables;
        ownWornEquips = live.Me.Equips;
        ownWornLevel = live.Me.User?.Level ?? 0;
        var info = live.Me.ToPcInfo(now);
        Func<Ms2.Ui.Items.Item, bool> canUse = it => Ms2.Ui.Items.ItemLevels.Usable(it, now);
        // an item in the slot the own buffs disable adds nothing (IsItemSlotDisabled, equipment.cpp:3005)
        var buffs = ownBuffs;
        ownWornSlotDisable = buffs?.ItemSlotDisable ?? 0;
        var worn = Ms2.Ui.Items.WornEquipment.Abilities(info, t.Items, t.ItemModels, canUse, buffs != null ? buffs.IsItemSlotDisabled : null, t.SetItems, live.FieldIsPvp,
            Ms2.Ui.Items.WornEquipment.PetTerm.Of(live.Me.Pet, live.Me.PetObjectId, t.Items, t.Pets));
        ownWornAbilities = worn;
        ownWeaponMaterial = Ms2.Ui.Items.WornEquipment.Of(info, t.Items)?.WeaponMaterial(canUse) ?? 0;
        FieldAudio.OwnWeaponMaterial(ownWeaponMaterial);   // its hit sounds decode ahead
        ownWornCooldown = worn != null && worn.TryGetValue(0x23, out int v) ? v : 0;
        ownWornPushResist = worn != null && worn.TryGetValue(0x27, out int r) ? r : 0;
        for (int i = 0; i < ownWornTiers.Length; i++)
            ownWornTiers[i] = worn != null && worn.TryGetValue(Ms2.Ui.Skills.SkillTierOptionTable.FirstAbility + i, out int tv) ? tv : 0;
    }

    /// <summary>
    /// DAT_143aea120 = CEquipment::GetAbilityRate(0x23) (skillslot.cpp:2350, mypc.cpp:4892, :4905): the own "skillCooldown"
    /// ability total over 1000 into the cooldowns' <see cref="Ms2.Ui.Skills.SkillCooltimes.AbilityRate"/>: the kept worn
    /// part, the own buffs and the hot time sum, with the PC bang events for a PC bang grade above 0 (PC::FUN_141658f30;
    /// updated by field entry and SetPcBang, OnSetPcbang scenestategame.cpp:7952). No allocation.
    /// </summary>
    void SampleAbilityRate()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        live.Cooltimes.AbilityRate = Ms2.Ui.Items.WornEquipment.AbilityRate(Ms2.Ui.Items.WornEquipment.AbilityTotal(
            ownWornCooldown, 0x23, ownBuffs, live.HotTimes, (live.Me.User?.PcBangGrade ?? 0) > 0));
    }
    Action unwatchQuickSlotState;
    Ms2.Ui.Skills.WeaponActionTable weaponActions;

    Action<IReadOnlyList<Ms2.Net.Packets.KeyBinding>> keysSentHandler;   // KeysSentToServer -> SendKeyTableSaveAll, on from the first table

    /// <summary>
    /// The live events that change what the quick slots show. The client queues a gray refresh on a bag item added or
    /// removed (UIMainPlayerInfo::vfunc_21 / vfunc_22, uimainplayerinfo.cpp:839), after UpdateSlotForItem rebinds the item's
    /// slot (:1357); here a bag change queues the gray state and item count of every slot. The skill book (the own
    /// FieldAddUser's, which arrives after the HUD is built, or a Job packet) and a key table packet rebind every slot; a key
    /// table mode 0 / 7 first reloads the slots' own entries from the page (OnShortkeyPageNotify).
    /// </summary>
    void WatchQuickSlotState()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        Action<int> onBook = _ => { slotRefreshWorld = null; playerInfo.RebindSlots(); };
        Action<long> onBag = _ => playerInfo.QueueSlotRefresh(Ms2.Ui.Hud.MainPlayerInfoController.RefreshGray | Ms2.Ui.Hud.MainPlayerInfoController.RefreshItemCount);
        // CKeyTable::OnKeyTable (keytable.cpp:285-375): mode 0 loads bindings + quick-slot pages; mode 7 updates pages.
        // Only mode 0 / 7's SetQuickSlotPage posts NotifyShortkeyPage, for a page in range (keytable.cpp:2547): the slots reload
        // their page and the page number follows; a mode 0 with useDefault 1 reads no pages and does not call it (:293-303)
        // Client OnKeyTable never calls UIGameOptionDialog::ReopenCurrentTab (its only caller is uikeysettingselectdialog.cpp:117).
        Action<int> onKeys = mode =>
        {
            slotRefreshWorld = null;
            hudModel.ServerKeys = live.KeyTable;
            hudModel.Keys.Locked = live.KeyTable.Locked;
            // the scene's pad check follows each mode 0 as at the build (a late table with the other kind's untouched pad rows)
            if (mode == 0) hudModel.Keys.ApplyInScene(live.KeyTable, PadDefaultsKind(), ScenePadKind());
            if (mode == 0 || mode == 7) playerInfo.OnKeyTable();
            playerInfo.RebindSlots();
            cooldownFeedbackTracker?.OnQuickSlotsChanged();
            if (mode == 9) OpenAskedKeySettingSelect();
        };
        Action<Ms2.Net.Packets.KeyBinding> onBind = live.SendKeyTableBind;
        Action<int> onPageChanged = live.SendKeyTableSetPage;
        Action onSkillSet = () => { slotRefreshWorld = null; playerInfo.ApplySkillSet(); }; // CSkillSystem::ApplySkillSet after Add / Remove
        // PC::FUN_14165f1f0 (pc.cpp:3447, :3457): MyPC holding or letting go an item queues FUN_1419f37f0(1), the gray state.
        // vfunc_127 / vfunc_128 change the layer 5 hands, so PC::UpdateWeaponAction and GetNormalAttackSkillId answer for the
        // new hands at once; an own put-on / put-off of a worn item does the same (EquipChanged, OwnHandsChanged)
        Action onHeld = OwnHandsChanged;
        // ours: a field move drops the quick slot edits and bag moves still waiting for their answer (their slots show the
        // server's page and bag)
        Action<Ms2.Net.Packets.RequestFieldEnter> onFieldMove = _ => { playerInfo.DropPredictions(); inventory?.DropMoves(); };
        live.SkillBookChanged += onBook;
        live.Items.Changed += onBag;
        live.Items.Added += playerInfo.OnItemAdded;
        live.KeyTableChanged += onKeys;
        hudModel.Keys.KeyBindingChanged += onBind;
        playerInfo.QuickSlotPageChanged += onPageChanged;
        live.OwnSkillSetApplied += onSkillSet;
        live.HeldItem.Changed += onHeld;
        live.Me.EquipChanged += onHeld;
        live.FieldMoveStarted += onFieldMove;
        live.OwnSkillSets.SaveKeySetting = playerInfo.SaveKeySetting;           // CKeyTable::SaveKeySetting of an open set
        unwatchQuickSlotState = () =>
        {
            live.SkillBookChanged -= onBook;
            live.Items.Changed -= onBag;
            live.Items.Added -= playerInfo.OnItemAdded;
            live.KeyTableChanged -= onKeys;
            hudModel.Keys.KeyBindingChanged -= onBind;
            hudModel.Keys.KeysSentToServer -= keysSentHandler;
            keysSentHandler = null;
            playerInfo.QuickSlotPageChanged -= onPageChanged;
            live.OwnSkillSetApplied -= onSkillSet;
            live.HeldItem.Changed -= onHeld;
            live.Me.EquipChanged -= onHeld;
            live.FieldMoveStarted -= onFieldMove;
            live.OwnSkillSets.SaveKeySetting = null;
        };
    }
    Ms2Godot.Net.ItemKinds slotKinds;
    Ms2.Ui.Skills.SlotField slotField;
    int? slotFieldId;

    /// <summary>
    /// The player state the HUD quick slots read (SkillSlot): the live session's bag, skill book and own hands, else the offline
    /// inventory and a new character's book of the HUD's job; the field data of the current map id (offline: the field of the
    /// HUD's xblock); the cooldowns the live session's (idle offline). The skill set is <see cref="Ms2.Ui.UiModel.SkillSets"/>, which a mount and the own effects fill.
    /// </summary>
    ClientConstants slotConstants;
    Ms2.Ui.Skills.GlideDataTable slotGlides;      // Table/glideData.xml, read once
    Func<bool> slotGrounded; Func<float> slotGroundDistance;
    Func<Ms2.Net.Packets.EquipItem, string> slotItemIcon;

    /// <summary>The job system the quick slots and the cooldown table read, rebuilt when the book changes.</summary>
    Ms2.Ui.Skills.JobSystem EnsureSlotJobs()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var tables = hudModel.Tables.Skills;
        object book = live?.SkillBook;
        int subJob = live != null ? 0 : hudModel.Player.SubJob;
        if (slotJobs == null || !Equals(slotJobsBook, book) || slotJobsSubJob != subJob)
        {
            slotJobs = new Ms2.Ui.Skills.JobSystem(tables)
            {
                IsFeatureEnabled = hudModel.IsFeatureEnabled, SkillSet = () => hudModel.SkillSets.Current, TierLevel = hudModel.SkillTiers.GetSkillLevel,
                NormalAttackSkill = () => hudModel.NormalAttackSkill, LapenshardLevel = id => hudModel.LapenshardSkillLevel(id),
            };
            slotJobs.Read(live != null ? live.SkillBook : UiFixture.NewCharacterSkillBook(tables.Jobs, hudModel.Player.SubJob / 10));
            (slotJobsBook, slotJobsSubJob) = (book, subJob);
        }
        return slotJobs;
    }
    /// <summary>The slot world's IsRiding (GetRidee is set) and PCBase::IsBattleRiding (pcbase.cpp:3182-3187: the ridee row's
    /// basic type is 1, battle), which the skill check's allowBattleRidingState / onlyBattleRidingState read (FUN_14176a380,
    /// skillslot.cpp:3254-3257). The client reads both live, so a kept world takes them again with its hp and sp.</summary>
    void SetSlotWorldRide(Ms2.Ui.Skills.SlotWorld w)
    {
        var m = IsInstanceValid(player) ? player.Mount : null;
        w.IsRiding = m != null;
        w.IsBattleRiding = m?.Data.Type == Ms2.Ui.RideOff.TypeBattle;
    }

    Ms2.Ui.Skills.SlotWorld QuickSlotWorld()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var tables = hudModel.Tables.Skills;
        EnsureSlotJobs();
        slotKinds ??= new Ms2Godot.Net.ItemKinds(assets.Packs);
        int? fieldId = live?.FieldId;
        if (slotField == null || slotFieldId != fieldId)
        {
            slotFieldId = fieldId;
            FieldData fd = null;
            try { fd = fieldId is { } id ? FieldData.FindById(assets.Packs, id) : FieldData.FindByXBlock(assets.Packs, xblock); }
            catch (Exception e) { GD.PushWarning("quick slot field data: " + e.Message); }
            slotField = fd == null ? null : new Ms2.Ui.Skills.SlotField
            {
                Id = fd.Id, MapType = fd.MapType, CheckFly = fd.CheckFly, CheckClimb = fd.CheckClimb,
                UseEPSkill = fd.UseEPSkill, UsePet = fd.UsePet, SkillUseDisableMask = fd.SkillUseDisableMask, PkMode = fd.PkMode,
            };
        }
        if (slotField != null)
        {
            slotField.GlobalSurvival = OnGlobalSurvivalField();
            slotField.SurvivalRules = slotField.GlobalSurvival && hudModel.Tables.Skills.Skills.IsGms2;   // only the global rows say which skills may be cast
        }
        var p = hudModel.Player;
        // PC::GetWeaponAction: the action PC::UpdateWeaponAction (pc.cpp:2838) picks for the own hands, offline the fixture
        // character's. Its hands are the layer 5 item, else FUN_141655ee0(slot, 1), the layer 0 item for a PC with no clone;
        // the equips hold layers 0 and 1 (WornEquips.Hand takes the layer 0 one), the held item is layer 5.
        // An own put-on / put-off takes this world again (OwnHandsChanged).
        weaponActions ??= assets.Table("table/weaponaction.xml") is { } wa ? Ms2.Ui.Skills.WeaponActionTable.Load(wa) : Ms2.Ui.Skills.WeaponActionTable.Empty;
        var me = live != null ? live.Me : OfflineMe();
        Ms2.Net.Packets.EquipItem Hand(int slot) => Ms2.Net.Packets.WornEquips.Hand(me.Equips, slot, Ms2Godot.Net.LiveSession.WornLayer);
        var world = new Ms2.Ui.Skills.SlotWorld
        {
            Tables = tables, ItemData = hudModel.Tables.Items.Get,
            ItemIcon = slotItemIcon ??= e => Ms2.Ui.Items.Item.GetIconPath(e, hudModel.Tables.Items.Get(e.Id), hudModel.Tables),
            Jobs = slotJobs, HasPc = hudModel.HasLocalPlayer,
            Level = p.Level, Hp = p.HpCur, Sp = p.SpCur, Ep = p.EpCur, Meso = p.Mesos,
            MaxHp = p.HpMax, MaxSp = p.SpMax, MaxEp = p.EpMax, AdditionalLevel = hudModel.Tables.Additional.GetLevel,
            Inventory = live != null ? live.Items.All : (OfflineInventory() != null ? offlineBook.All : Array.Empty<Ms2.Net.Packets.EquipItem>()), TabOf = slotKinds.TabOf,
            Field = slotField,
            SkillSetActive = hudModel.SkillSets.Current != null,                 // FUN_140930d70
            // MyPC::CanUseItem = PC::CanUseItem (pc.cpp:4683) on the own player: the PC bang grade, the premium time, the wedding
            // manager and the character id, as the bag reads them (offline the record-only default)
            CanUseItem = live?.CanUseOwnItem,
        };
        SetSlotWorldRide(world);
        Ms2.Ui.Skills.SkillCast.OwnDead(world, live?.Me);
        slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs);
        world.SummonRideSkill = slotConstants.Int("SummonRideSkillID", world.SummonRideSkill);
        world.GlideItemSkill = slotConstants.Int("GlideItemSkillID", world.GlideItemSkill);
        world.SummonPetSkill = slotConstants.Int("SummonPetSkillID", world.SummonPetSkill);
        // FUN_14176a8c0's glide checks (skillslot.cpp:3156-3189): the glide rows, the GM glide row and level, the own feet
        world.GmGlideSkill = slotConstants.Int("GmGlideSkillID", world.GmGlideSkill);
        world.GmLevel = ChatLog?.GmLevel() ?? 0;
        world.Glides = slotGlides ??= Ms2.Ui.Skills.GlideDataTable.Shared(assets.Packs);
        world.Grounded = slotGrounded ??= () => player != null && IsInstanceValid(player) && player.Grounded;
        world.GroundDistance = slotGroundDistance ??= () => player != null && IsInstanceValid(player) ? player.GroundDistance : float.PositiveInfinity;
        // PC::UpdateWeaponAction (pc.cpp:2838) and GetNormalAttackSkillId (:2885-2888) take the layer 5 item first: the held item
        // (FUN_14165f1f0's CItem, equipped through vfunc_127), in the hands its model has a group for (CEquipment::FUN_1411ec190,
        // equipment.cpp:2174-2196): a preset without an item model fills no hand and the worn weapons stay
        var heldEquip = live?.HeldItem.Equip;
        var heldModel = heldEquip != null ? hudModel.Tables.ItemModels.ForItem(hudModel.Tables.Items.Get(heldEquip.Id)) : null;
        var right = heldModel?.HasSlotType(5) == true ? heldEquip : Hand(5);
        var left = heldModel?.HasSlotType(4) == true ? heldEquip : Hand(4);
        world.Weapon = weaponActions.HeldAction(right, left, hudModel.Tables.Items.Get, world.CanUse) is { } action
            ? (action.RightHand, action.LeftHand) : null;
        world.RightHandSkill = right != null ? hudModel.Tables.Items.Get(right.Id)?.ObjectWeaponSkillId ?? 0 : 0;
        world.NormalAttackSkill = Ms2.Ui.Skills.SkillCast.NormalAttackSkillId(
            world.Weapon is { } hands ? weaponActions.FindAction(hands.Right, hands.Left) : null, weaponActions, world.RightHandSkill);
        hudModel.NormalAttackSkill = world.NormalAttackSkill;
        // WorldService::FUN_141bdb660 -> CubeMapInformationService::FUN_1410c3cd0: the home's rows of the kind, for the own account and party
        if (live != null) world.CubeState = kind => live.CubeMap.PermissionApplies(kind, live.OwnAccountId, hudModel.HasLocalPlayer, live.Party.IsMemberByAccountId);
        world.IsFeatureEnabled = hudModel.IsFeatureEnabled;
        world.RunningLevel = () => RunningOwnCast()?.Level;
        world.HasEffect = (id, level, count, compare) => ownBuffs?.Has(id, level, count, compare) == true;
        // FUN_14176a8c0 (skillslot.cpp:3190-3262): requireEffect and the blocked effect groups read the own buffs; the held object's
        // skill, the instance type (DAT_143ab287c), the lapenshard skill grades, the own pet and the map type 9 field
        world.TakeBuffs(() => ownBuffs);
        SlotWorldLive(world, live);
        world.IsMapType9 = id => slotField != null && slotField.Id == id && slotField.MapType == 9;
        world.EmotionLevel = id => live?.Emotions.LevelOf((int)id) is { } lv ? (ushort)lv : null;
        world.LapenshardLevel = id => hudModel.LapenshardSkillLevel(id);
        // a lapenshard dropped on a quick slot (skillslot.cpp:581-590): MyPC::FUN_14152f860 and CItemLapenshardTable::GetEquipMask
        world.LapenshardEquipped = id => live != null && live.Lapenshards.IsEquipped(id, rid => hudModel.Tables.Lapenshards.Mask(rid) != null);
        world.LapenshardEquipMask = id => (int)(hudModel.Tables.Lapenshards.Mask(id) ?? 0);
        // Unk_SsBuffs::FUN_140970bf0 and IsSkillUseDisabled (skillslot.cpp:1370-1380, :3311-3325): the own buffs' silence
        world.BuffSkillMask = ownBuffs?.SkillUseDisableMask ?? 0;
        // the global rows' trophies and target (CSkillSystem::CheckConditions, skillsystem_gms2.cpp:499)
        world.AchieveCleared = slotAchieveCleared ??= SlotAchieveCleared;
        world.HasTarget = slotHasTarget ??= OwnCastHasTarget;
        world.SkillUseDisabled = slotSkillUseDisabled ??= id => ownBuffs?.IsSkillUseDisabled(id) == true;
        world.ItemSlotDisabled = slotItemSlotDisabled ??= slot => ownBuffs?.IsItemSlotDisabled(slot) == true;   // Unk_SsBuffs::IsItemSlotDisabled (skillslot.cpp:3285, :3293)
        SlotCooldowns(world);
        return world;
    }

    /// <summary>The gate inputs of FUN_14176a8c0 that change without a field change: the held object's skill (0x21), the instance
    /// type (DAT_143ab287c, 0x20) and a pet the local player tames in its trap area (0x1d). A world kept across checks (the compact tab's, the own
    /// skill state's poll and hold) takes them again at each check, as the client reads them there. 0 B.</summary>
    void SlotWorldLive(Ms2.Ui.Skills.SlotWorld world, Ms2Godot.Net.LiveSession live)
    {
        world.HeldItemSkill = HeldItemSkillOf(live);
        world.GameMode = live?.CurrentEntry?.InstanceType ?? 0;
        world.PetNearby = live != null && Ms2Godot.Net.LiveTamingBars.Live?.TamingPetInTrapArea() == true;
    }

    Func<int, int, bool> slotAchieveCleared;
    Func<Ms2.Ui.Skills.SkillLevelData, bool> slotHasTarget;

    /// <summary>CAchieveManager::IsGradeCleared for a skill that needs a trophy; grade 0 is the trophy's highest one, a trophy
    /// without data is never cleared.</summary>
    static bool SlotAchieveCleared(int id, int grade) => Ms2Godot.Net.LiveSession.Instance?.Achieves is not { } book
        || book.Find(id) is { } a && book.IsGradeCleared(id, grade != 0 ? grade : a.Data.MaxGrade);

    Func<uint, bool> slotSkillUseDisabled;     // the slot worlds' own-buff checks, made once (they read ownBuffs at the call)
    Func<int, bool> slotItemSlotDisabled;

    Ms2.Net.Packets.ItemBook offlineBook;     // the offline inventory's items

    Ms2.Net.Packets.InventoryView OfflineInventory()
    {
        if (offlineInventory != null) return offlineInventory;
        return MakeOfflineInventory();          // apart: its closures would be made on every call of this one
    }

    Ms2.Net.Packets.InventoryView MakeOfflineInventory()
    {
        var kinds = new Ms2Godot.Net.ItemKinds(assets.Packs);
        var book = new Ms2.Net.Packets.ItemBook { TabOf = kinds.TabOf, BaseSlots = Ms2Godot.Net.BagSlotTable.Load(assets.Packs) };
        foreach (var g in UiFixture.InventoryItems().GroupBy(i => kinds.TabOf(i.Id)))
            book.Apply(new Ms2.Net.Packets.ItemMessage.LoadTab(g.Key, g.ToList()));
        offlineBook = book;
        return offlineInventory = new Ms2.Net.Packets.InventoryView(book)
        {
            // no server: the requests are only logged
            RequestMove = (uid, slot) => GD.Print($"inventory: move {uid} to cell {slot} is not sent (offline)"),
            RequestEquip = (uid, slot, kind) => GD.Print($"inventory: equip {uid} at slot {slot} kind {kind} is not sent (offline)"),
            RequestUnequip = uid => GD.Print($"inventory: unequip {uid} is not sent (offline)"),
            RequestSwapEquip = (uid, slot) => GD.Print($"inventory: swap {uid} to slot {slot} is not sent (offline)"),
            RequestEquipGem = (uid, slot) => GD.Print($"inventory: gem {uid} at slot {slot} is not sent (offline)"),
        };
    }

    // ---- skill window: uiskillbooktreedialog run by its own ActionScript, UISkillBookTreeDialog's C++ side as SkillBookTreeController --

    // ---- npc shop lives in HudScene.Shop.cs ----

    MovieDialog skillBookMovie;                 // from open until OnEndClose
    Ms2.Ui.Hud.SkillBookTreeController skillBook;
    int[] skillShot;                            // --skillbook subJob[,level]
    string quickSlotShot;                       // --quickslots slot:skill[:item[:uid]];...

    int[] quickSlotPlayer;                      // --quickslots-player subJob[,level]: the shot's job and level

    /// <summary>The shot's key table: a new character's packet with page 0 holding the given quick slot entries.</summary>
    static Ms2.Net.Packets.ServerKeyTable QuickSlotShotTable(string spec)
    {
        var entries = spec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split(':').Select(long.Parse).ToArray())
            .Select(v => ((int)v[0], new Ms2.Net.Packets.QuickSlotEntry((int)v[1], v.Length > 2 ? (int)v[2] : 0, v.Length > 3 ? v[3] : 0))).ToArray();
        var t = new Ms2.Net.Packets.ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(0, true, null, 0, null)));
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(7, false, null, 0,
            new IReadOnlyList<(int, Ms2.Net.Packets.QuickSlotEntry)>[] { entries })));
        return t;
    }

    /// <summary>CUIService::ToggleDialog(0x4f2d): open when closed, else vfunc_67.</summary>
    void ToggleSkillBook()
    {
        if (skillBook == null || skillBook.IsClosed) OpenSkillBook();
        else skillBook.Close();
    }

    /// <summary>
    /// The player a skill tooltip reads (ASTooltip's owner PC): its job system, level, quests, quick slots and hands. The hands
    /// are PC::GetEquipItemLayer0(5 / 4) (pc.cpp:1340), the own FieldAddUser's layer 0 equips (RH, LH), offline none.
    /// </summary>
    Ms2.Ui.Skills.SkillTooltipPlayer SkillTooltipPlayer(Ms2.Ui.Skills.JobSystem jobs)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        return new Ms2.Ui.Skills.SkillTooltipPlayer
        {
            Jobs = jobs,
            Level = hudModel.Player.Level,
            JobGroup = hudModel.Player.JobGroup,
            MissingAchieveText = (id, grade) =>
            {
                if (live?.Achieves is not { } book || book.DataOf(id) is not { } trophy) return "";
                int need = grade != 0 ? grade : trophy.MaxGrade;
                return book.IsGradeCleared(id, need) ? "" : hudModel.RequireAchieveText(id, need);
            },
            IsQuestRewarded = id => live?.Quests.Get((int)id)?.State == 2,
            QuestName = id => questTable?.QuestName((int)id) ?? "",
            QuickSlotOf = id => hudModel.ServerKeys?.FindQuickSlotBySkillAndItemUid((int)id, 0) ?? -1,
            EquipSubtype = slot => live?.Me.Equips?.FirstOrDefault(e => (int)e.Slot == slot) is { } eq
                ? hudModel.Tables.Items.Get(eq.Id)?.EquipSubtype ?? 0 : 0,
        };
    }

    /// <summary>
    /// Opens the skill window over the live session's skill book and skill points, asking the server for the saved tabs
    /// (RequestSkillBookTree mode 0, a read request) and answering the dialog with its 0x10C reply; with no live session, over a
    /// new character's book of the HUD's job (<see cref="UiFixture.NewCharacterSkillBook"/>) and a reply with no tabs. A live
    /// session without its book yet opens nothing. Everything that would change the book is only logged.
    /// </summary>
    void OpenSkillBook()
    {
        // vfunc_73 (uiskillbookautodistributedialog.cpp:543-556): with SurvivalContents01 the window does not open on a survival field
        if (hudModel.IsFeatureEnabled(158) && OnGlobalSurvivalField()) return;
        if (GuideRefusesOpen(hudModel.IsFeatureEnabled(0xca) ? "SkillBookTreeDialog_jobchange01" : "SkillBookTreeDialog")) return;
        if (skillBookMovie != null) skillBook.CloseAtOnce();      // its close tween may still run
        if (skillBookMovie != null) { skillBookMovie.Host.Unload(); skillBookMovie.QueueFree(); skillBookMovie = null; }      // it never loaded
        var live = Ms2Godot.Net.LiveSession.Instance;
        var tables = hudModel.Tables.Skills;
        var book = live != null ? live.SkillBook : UiFixture.NewCharacterSkillBook(tables.Jobs, hudModel.Player.SubJob / 10);
        if (book == null) { GD.Print("skill book: the live session has no skill book yet"); return; }
        var jobs = Ms2.Ui.Skills.JobSystem.ForPlayer(hudModel, book);   // with the held skill set (JobSystemCli::vfunc_1 / vfunc_2)
        var c = new Ms2.Ui.Hud.SkillBookTreeController
        {
            JobChange01 = hudModel.IsFeatureEnabled(0xca),
            IsGms2 = live?.GameProfile.IsGms2 == true,
            Jobs = jobs,
            Points = live?.SkillPoints ?? new Ms2.Ui.Skills.SkillPoints(),
            IsQuestRewarded = id => live?.Quests.Get((int)id)?.State == 2,
            TabPrice = () => (uint)Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("SkillBookTreeAddTabFeeMerat", 1000),
            CanPayTab = price => Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) >= price,   // HasMeret: GetMeratBalance, the wallet sum
            GmLevel = () => ChatLog?.GmLevel() ?? 0,
            RedMeratBalance = () => hudModel.Player.RedMerat,                                    // HasMoney: GetRedMeratBalance
            HasTabCoupon = () => BagHasUsableTag(SkillTabCouponTag),
            CheckEntryName = name => CommunityChecker().CheckAutoDistributeEntryName(name, out var msg) != 0 ? msg : null,
            FieldLimitsSkillSet = () => live?.FieldHasLimitContent(0x10) ?? false,   // uiskillbookautodistributedialog.cpp:625
        };
        // ASTooltip(pPlayer, 0x10, 2).FUN_1409e1c50(id, level, 1) (uiskillbookautodistributedialog.cpp:2061)
        var tipPlayer = SkillTooltipPlayer(jobs);
        c.SkillTooltip = (d, id, level) =>
        {
            tipPlayer.Level = hudModel.Player.Level;
            tipPlayer.DialogSimulator = d.Simulator;
            return Ms2.Ui.Skills.SkillTooltip.Build(hudModel.Tables, tipPlayer, id, level, 0x10, true);
        };
        c.Button += name =>
        {
            if (name == "onLapenshardBtn") ToggleLapenshard();      // the skill book's lapenshard button: ToggleDialog(0x4f6d)
            else GD.Print($"skill book: {name} is not sent (display only)");
        };
        c.AutoTable = Ms2.Ui.Skills.AutoDistributeTable.Load(assets.Packs);
        c.OpenAutoDistribute = presets => OpenSkillAutoDistribute(c, presets);
        c.AutoDistributeClosed = () => skillAutoDistribute == null || skillAutoDistribute.IsClosed;
        c.CloseAutoDistribute = () => skillAutoDistribute?.Close();
        c.RegisterShortcut = skill => playerInfo?.AddSkillFromBook(skill);      // RegisterShortcut: FUN_14092fac0 on the key table's page
        c.InBattle = () => live?.SelfInBattle ?? false;
        c.Sound += key => FieldAudio.Instance?.PlayUi(key);
        c.ChatLine += (text, kind) => ChatLog.AddSystemLine(text, kind);
        c.SystemNotice += SystemNoticeText;
        c.PaymentShort += OpenSkillTabPayment;
        if (live != null) c.Send = live.SendSkillBook;
        Action<Ms2.Net.Packets.SkillBookTreePacket> onTree = c.OnSkillBookTree;
        // the status events the open window listens to (UISkillBookTreeDialog vfunc_oa0_7 / 9 / 28): the local player's job
        // packet modes 0, 2 and 7 close it, mode 1 only re-reads the book, 9, 10 and 11 refresh it (OnJob, scenestategame.cpp:7456)
        Action<int> onJob = mode => c.OnJob(mode, live?.SkillBook);
        Action onPoints = c.OnSkillPointsChanged;
        Action<Ms2.Ui.StatusEvent> onStatus = e =>
        {
            if (e == Ms2.Ui.StatusEvent.Level) c.OnLevelChanged(hudModel.Player.Level);
            else if (e == Ms2.Ui.StatusEvent.SkillTier) c.OnSkillTierChanged();   // vfunc_oa0_21 (uiskillbookautodistributedialog.cpp:899)
        };
        hudModel.Changed += onStatus;
        if (live != null)
        {
            c.RequestTree += live.RequestSkillBookTree;
            live.SkillBookTree += onTree;
            live.SkillBookChanged += onJob;
            live.SkillPointsChanged += onPoints;
        }
        else c.RequestTree += () => Callable.From(() => c.OnSkillBookTree(UiFixture.NoSkillTabs())).CallDeferred();
        var m = NewSkillBookView(c);
        c.Unloaded += () =>
        {
            hudModel.Changed -= onStatus;
            if (live != null) { live.SkillBookTree -= onTree; live.SkillBookChanged -= onJob; live.SkillPointsChanged -= onPoints; }
            // the dialog it has now: a changed screen gives it another one (ReplaceSkillBookView)
            if (skillBook == c && skillBookMovie is { } shown)
            {
                skillBookMovie = null;
                shown.Host.Unload();
                shown.QueueFree();
            }
            gameMenu?.OnDialogClosed(0x4f2d);
        };
        skillBook = c; skillBookMovie = m;
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4f2d);
        // UISkillBookTreeDialog::OnLoadInit (uiskillbookautodistributedialog.cpp:538) tells a loaded reward notify it opened, vfunc_67 (:514) that it closed
        // The movie is not loaded for the book: the HUD keeps the state and hands it over when the first toast creates the controller.
        skillBookOpen = true;
        rewardNotify?.NotifySkillBookDialog(true);
        c.Unloaded += () => { skillBookOpen = false; rewardNotify?.NotifySkillBookDialog(false); };
    }

    // ---- MS2_PERF: the timing run (PerfLog) -------------------------------------------------------------------------

    string perfState = "loading";
    int perfFrame = -1;
    static readonly string[] PerfDialogs = (TestHooks.Env(Hook.PERF_OPEN) ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    bool perfShopOpensInventory;

    /// <summary>Opens (or closes) one of the MS2_PERF_OPEN windows.</summary>
    void PerfToggle(string d, bool open)
    {
        switch (d)
        {
            case "inventory": ToggleInventory(); break;
            case "myinfo": ToggleMyInfo(); break;
            case "skill": ToggleSkillBook(); break;
            case "quest": ToggleQuestLog(); break;
            case "worldmap": ToggleWorldMap(); break;
            // a shop opened with the inventory closed opens it beside itself (UIShopDialog::vfunc_66 "openWindowPos") and
            // leaves it open when it closes; the run closes it with the shop, so every shop open measures the shop and the
            // inventory it opened, and the windows after it start with the inventory closed
            case "shop":
                if (open) { perfShopOpensInventory = inventory == null || inventory.IsClosed; OpenShop(); }
                else
                {
                    shop?.Close();
                    if (perfShopOpensInventory && inventory != null && !inventory.IsClosed) inventory.Close();
                    perfShopOpensInventory = false;
                }
                break;
            case "options": if (open) OpenGameOption(0); else CloseAllDialogs(); break;
            case "meratmarket": if (open) OpenMeratMarket(); else meratMarket?.Close(); break;
            case "meratregister": if (open) OpenMeratMarketRegister(); else meratRegister?.Close(); break;
            case "blueprintmarket": if (open) OpenBlueprintMarket(); else blueprintMarket?.Close(); break;
            case "achieve": ToggleAchieve(); break;
            case "closet": ToggleCloset(); break;
            // the bank and the black market open only on a live session: here their movie and controller, with empty books
            case "bank": PerfOwnWindow(open, () => new StoreDialogController { Book = new() }); break;
            case "blackmarket":
                PerfOwnWindow(open, () => new BlackMarketDialogController(new()) { Table = hudModel.Tables.BlackMarket, Searchable = hudModel.Tables.BlackMarketSearchable });
                break;
        }
    }

    MovieDialog perfOwn;

    void PerfOwnWindow(bool open, Func<UiController> make)
    {
        if (perfOwn != null) { perfOwn.Host.Unload(); perfOwn.QueueFree(); perfOwn = null; }
        if (open) uiRoot.AddChild(perfOwn = new MovieDialog(assets, make(), hudModel, ScreenMode.PixelSize(GetWindow())));
    }

    GateMark perfOpen;

    static readonly int PerfRepeat = int.TryParse(TestHooks.Env(Hook.PERF_REPEAT), out var r) && r >= 2 ? r : 2;
    static readonly bool PerfMem = !string.IsNullOrEmpty(TestHooks.Env(Hook.PERF_MEM));
    static readonly int PerfMemHold = int.TryParse(TestHooks.Env(Hook.PERF_MEM_HOLD), out var h) ? h : 0;

    /// <summary>
    /// The end of a perf run (MS2_PERF_QUIT): exit 0, or 3 when a library with a precompiled image was bound from memory
    /// before the images went in (<see cref="Precompiled.Early"/>: its code ran under the JIT, so the run's numbers are not
    /// the game's).
    /// </summary>
    void PerfQuit()
    {
        if (Precompiled.Early.Count > 0)
        {
            PerfLog.Print($"FAIL precompiled code: bound from memory before the images: {string.Join(", ", Precompiled.Early)}");
            GetTree().Quit(3);
            return;
        }
        GetTree().Quit(0);
    }

    /// <summary>
    /// MS2_PERF_MEM: memory lines (<see cref="PerfLog.Memory"/>) after 600 idle frames (field with the HUD), then for each
    /// window in MS2_PERF_OPEN: 100 frames after opening it, 100 frames after closing it, and 100 frames after 20 more
    /// open/close cycles (10 frames apart). Then MS2_PERF_MEM_HOLD idle frames ("mem hold" printed first, for a heap dump
    /// from outside), and MS2_PERF_QUIT quits.
    /// </summary>
    void PerfMemory(string label)
    {
        PerfLog.Memory(label);
        lock (MovieDialog.Opened)
        {
            var alive = MovieDialog.Opened.Where(x => x.Player.TryGetTarget(out _)).GroupBy(x => x.Movie).Select(g => $"{g.Key} {g.Count()}");
            PerfLog.Print($"mem [{label}] players made {MovieDialog.Opened.Count}, alive: {string.Join(", ", alive)}");
        }
    }

    void PerfMemScript()
    {
        const int Per = 700;
        int at = perfFrame - 600;
        if (at == 0) { PerfMemory("field + HUD"); return; }
        if (at < 0) return;
        int i = at / Per, t = at % Per;
        if (i >= PerfDialogs.Length)
        {
            int e = at - PerfDialogs.Length * Per;
            if (e == 0) { PerfMemory("end"); PerfLog.Print($"mem hold {PerfMemHold} frames, pid {System.Environment.ProcessId}"); }
            if (e == PerfMemHold + 1 && TestHooks.Env(Hook.PERF_QUIT) != null) PerfQuit();
            return;
        }
        string d = PerfDialogs[i];
        if (t == 1) PerfToggle(d, true);
        else if (t == 100) { PerfMemory(d + " open"); PerfToggle(d, false); }
        else if (t == 199) PerfMemory(d + " closed");
        else if (t >= 200 && t <= 200 + 39 * 10 && (t - 200) % 10 == 0) PerfToggle(d, (t - 200) / 10 % 2 == 0);
        else if (t == 690) PerfMemory(d + " after 20 cycles");
    }

    /// <summary>
    /// After the field is loaded: 600 idle frames, then for each window in MS2_PERF_OPEN (inventory, myinfo, skill, quest,
    /// worldmap, shop, options) an open (cold), a close, a second open (warm) and a close, 100 frames apart, each open's
    /// whole call timed; MS2_PERF_REPEAT=N opens each N times ("open 3" ... after the warm one), for the JIT's tier-up curve.
    /// Then MS2_PERF_QUIT quits.
    /// </summary>
    void PerfScript()
    {
        perfFrame++;
        if (perfFrame == 0) { perfState = "idle"; PerfLog.Restart(); }
        if (PerfMem) { PerfMemScript(); return; }
        int at = perfFrame - 600, per = 200 * PerfRepeat;
        if (at >= PerfDialogs.Length * per) { PerfTail(at - PerfDialogs.Length * per); return; }
        if (at < 0 || at % 100 != 0 && at % 200 != GateOpenFrames) return;
        int i = at / per, step = at / 100 % (2 * PerfRepeat);
        string d = PerfDialogs[i];
        if (at % 200 == GateOpenFrames)
        {
            // the open and its next frames, as the perf gate's window: what they allocated and the tables they had to parse
            var now = GateMark.Now();
            PerfLog.Print($"opened {d} ({step / 2 + 1}): main {(now.Main - perfOpen.Main) / 1048576.0:0.00} MB, all threads {(now.Total - perfOpen.Total) / 1048576.0:0.00} MB, " +
                          $"gc {now.Gc0 - perfOpen.Gc0}, tables parsed {now.CacheParses - perfOpen.CacheParses}{FirstUseNames(perfOpen)}");
            return;
        }
        long jit0 = System.Runtime.JitInfo.GetCompiledMethodCount();
        var jitTime0 = System.Runtime.JitInfo.GetCompilationTime();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool open = step % 2 == 0;
        if (open) perfOpen = GateMark.Now();
        PerfToggle(d, open);
        PerfLog.Print($"{(open ? (step == 0 ? "cold open" : step == 2 ? "warm open" : $"open {step / 2 + 1}") : "close")} {d}: call {sw.Elapsed.TotalMilliseconds:0.0} ms, " +
                      $"jit {System.Runtime.JitInfo.GetCompiledMethodCount() - jit0} methods {(System.Runtime.JitInfo.GetCompilationTime() - jitTime0).TotalMilliseconds:0.0} ms");
        perfState = open ? d + " open" : "idle";
        PerfLog.Restart();
    }

    /// <summary>
    /// After the windows: 200 idle frames, 200 with a mouse move each frame (no window open), then inventory, character and skill
    /// book opened and 200 frames idle and 200 with mouse moves; then inventory opened and closed 10 times, a full collection, and
    /// the count of movie players still alive by movie.
    /// </summary>
    void PerfTail(int t)
    {
        void Mode(string s) { perfState = s; PerfLog.Restart(); }
        if (perfState.StartsWith("mouse")) Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(300 + t % 400, 200 + t % 300), Relative = new Vector2(1, 1) });
        switch (t)
        {
            case 0: CloseAllDialogs(); Mode("idle, 0 open"); break;
            case 200: Mode("mouse, 0 open"); break;
            case 400: ToggleInventory(); ToggleMyInfo(); ToggleSkillBook(); Mode("idle, 3 open"); break;
            case 500: Mode("idle, 3 open"); break;
            case 700: Mode("mouse, 3 open"); break;
            case 900: CloseAllDialogs(); skillBook?.Close(); Mode("idle"); break;
        }
        if (t == 990 || t == 1250) PerfViews(t);
        if (t >= 1000 && t < 1200 && t % 10 == 0) ToggleInventory();
        if (t == 1250)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            lock (MovieDialog.Opened)
            {
                var alive = MovieDialog.Opened.Where(x => x.Player.TryGetTarget(out _)).GroupBy(x => x.Movie).Select(g => $"{g.Key} {g.Count()}");
                PerfLog.Print($"players made {MovieDialog.Opened.Count}, alive after GC: {string.Join(", ", alive)}");
            }
            PerfLog.Print($"managed heap after GC {GC.GetTotalMemory(false) / 1048576.0:0} MB");
            if (As3View.CheckRuns > 0) PerfLog.Print($"{Hook.PERF_SYNCCHECK}: {As3View.CheckRuns} full syncs, {As3View.CheckDiffs} differences");
        }
        if (t == 1300 && TestHooks.Env(Hook.PERF_QUIT) != null) PerfQuit();
    }

    /// <summary>Headless checks: the cut scene movie state the HUD plays when there is no live session (an offline HUD has none).</summary>
    public Ms2.Ui.Hud.CutSceneMovie OfflineCutSceneMovie { get; set; }

    /// <summary>UICutSceneMovie (0x4e7e): a usm movie plays full screen (<see cref="TickCutSceneVideo"/>); a swf movie plays in the
    /// pane's own movie (<see cref="TickCutSceneSwf"/>).</summary>
    void TickCutSceneMovie(double realDelta)
    {
        var movie = Ms2Godot.Net.LiveSession.Instance?.Movie ?? OfflineCutSceneMovie;
        TickCutSceneVideo(movie);                // every frame: a stopped movie takes its layer down
        TickCutSceneSwf(movie, realDelta);
    }

    ulong slotRefreshTick;
    long barStepped;                // when the main bar's time was last let pass
    readonly Ms2.Ui.InputHoldWatch inputHolds = new() { Log = m => GD.PushWarning(m) };

    public override void _Process(double delta)
    {
        PerfLog.Frame(perfState);
        if (Ms2.Ui.FieldMoveCover.Up || inputHolds.Any || Ms2.Ui.InputHoldWatch.Held() != 0)
            inputHolds.Tick(Time.GetTicksMsec(), World.FieldContents.CoverDue);
        TickCutSceneMovie(Ms2Godot.GameClock.Real(delta));   // UICutSceneMovie's pane
        WeddingTick();                                        // WeddingManager::RefreshTicketsIfDirty, the hall list's vfunc_72
        CinematicTick();                                      // UICutSceneCinematic's pane (0x4e52)
        MassiveEventTick();                                   // UIMassiveEvent::vfunc_15: the step countdown
        MusicConcertTick();
        itemEditFlow.Current?.Tick();                         // UIItemEditDialog::vfunc_15
        beautyFlow.Current?.Tick();                           // UIBeautyShopDialog::vfunc_15
        itemColoringFlow.Current?.Tick();                     // UIItemColoringDialog::vfunc_15
        InstrumentTick();                                     // UIPlayInstrumentDialog::vfunc_72
        WriteMusicTick();                                     // UIWriteMusicDialog::vfunc_72
        TriggerTimerTick();                                   // UITriggerTimerDialog::vfunc_72
        TypingGameTick();                                     // UITypingGameDialog::vfunc_72
        QuizTick();                                           // UIQuizDialog::vfunc_72 and UIOxQuizDialog::vfunc_72
        MicrogameTick();                                      // UIMicroGameRps / UIMicroGameCoupleDance hide checks, the event window's refresh
        TeamFlagGaugeTick();                                  // UIPvPTeamFlagGagueDialog::vfunc_72
        GuildTeamTick();                                      // UIPvPGuildTeamDialog::vfunc_72
        PvpObserverTick();                                    // UIPvPObserverDialog::vfunc_72
        RoomTimerTick();                                      // UITimerDialog::vfunc_72
        EventFieldTick();                                     // UIEnterEventFieldDialog::vfunc_72
        NpcDuelHpBarTick();                                   // UINpcDuelHPBarDialog::vfunc_72
        GameRankingTick();                                    // CGameRankingCli::Update + UIGameRankingDialog::vfunc_72
        rewardNotify?.Update();                               // UIRewardNotify::vfunc_15: the held toasts
        gameMenu?.Update();                                   // UIGameMenuDialog::vfunc_15: a dirty menu refreshed
        TickClickedKeys();                                    // WorldService::OnTick's FUN_141bcd960: the clicked keys injected
        TickWheelKey();                                       // a wheel key held through a frame and a physics step goes up (HudScene.MouseKeys)
        TickTouch(delta);                                     // the touch controls (HudScene.Touch), idle while they are off
        TickPad(delta);                                       // MS2InputService::OnTick + the pad keys' presses (HudScene.Pad)
        TickOwnQueued();                                      // StateSkill::FUN_1417f11d0: the queued press
        TickOwnPause();                                       // StateSkill::vfunc_3's UpdatePause (stateskill.cpp:624)
        TickOwnAttacks();                                     // StateSkill::TextKeyEvent: the own cast's attack points
        TickOwnSync();                                        // StateSkill::SendChargeState: the mode 2 sync
        TickOwnTagMagics();                                   // CMagic::FUN_14145de80: the own magics' tag areas
        Net.LiveSession.Instance?.SyncOwnMagicEffects(ownTagMagics);   // CMagic m_nEffectId: their scene effects
        TickCooltimes();                                      // CSkillSystem::Update: the cooldowns
        TickSkillTiers();                                     // PC::Update's CSkillTierOptionManager::Update: status 0xe
        ownBuffs?.UpdateEffects();                            // AdditionalCliList::UpdateEffects: the own buffs' keep effects
        playerInfo?.UpdateInfinitySp();                       // AdditionalCliList::Update's UpdateInfinitySP: the SP bar's infinity mark
        TickCompact();                                        // CSkillSystem::Update's compact lists, State::vfunc_8's pick
        SkillCompactPadKeys();                                // UISkillCompactControlDialog::vfunc_13: the pad's keys for the hot key
        TickConstructHelp();                                  // MyPC::vfunc_135: the build HUD follows the cube mode
        TickCameraZoomKeys();                                 // CTargetCameraMode / CHomeCameraMode::vfunc_9: the zoom actions held
        TickItemPreviewHud();                                 // UISceneGamePlay::vfunc_15: ItemPreviewMgr::SetHudMode from the itemPreview key
        TickAutoEquip();                                      // MyPC::vfunc_53: Unk_Inventory::ProcessAutoEquipQueue
        TickPetAutoPotion();                                  // StateIdlePet::vfunc_3: CPet::FUN_140b11180, the pet's auto potion
        TickObserving();                                      // MyPC's per-frame spectate check (mypc.cpp:2982-2988)
        TickStateObserver();                                  // StateObserver::vfunc_3 (stateobserver.cpp:304-316)
        TickChannelNotice();                                  // a channel change without a loading screen
        TickReconnectNotify();                                // over the loading cover while that is up
        TickPhotoMode();                                      // client-only Photo Mode exit guards
        ChatLog.Process();                                    // UIMessengerBrowser::vfunc_15
        if (CommunityPopup is { IsOpen: true }) CommunityPopup.Tick(delta);   // UICommunityPopup::vfunc_15
        foreach (var (_, c) in messengers) c.Process();      // UIMessenger::vfunc_15
        groupBrowser?.Process();                              // UIGroupMessengerBrowser::vfunc_15
        TickPhoneChat(delta);
        if (ChatEmoticonOpen) chatEmoticon.Process();          // UIChatEmoticonDialog::vfunc_15
        if (FittingDollOpen) fittingDoll.Update();             // UIFittingDollDialog::vfunc_15 (@0x141933a90)
        if (ItemMultiOpenOpen) itemMultiOpen.Tick();                          // UIItemMultiOpenBoxDialog::vfunc_15
        if (itemBreak is { IsClosed: false }) itemBreak.Tick();               // UIItemBreakDialog::vfunc_15
        if (itemLock is { IsClosed: false }) itemLock.Tick();                 // UIItemLockDialog::vfunc_15 (uiitemlockdialog.cpp:333)
        TickPartySearch();                                                   // UIPartySearchDialog::vfunc_15
        TickPartyDps();                                                      // UIPartyDPSDialog::vfunc_72
        TickChaosDps();                                                      // UIChaosDPSDialog::vfunc_72
        TickIndividualDps();                                                 // UIIndividualDPSDialog::vfunc_72
        TickPerformance();                                                   // CMainSystem::OnTick's rate, UIPerformanceDialog::vfunc_72
        TickAdPush();                                                        // UIAdPushDialog::vfunc_72
        TickDungeonRoom();                                                   // UIDungeonRoomDialog's list
        TickDungeonSearchSetting();                                          // UIDungeonSearchSettingDialog's list
        TickDungeonSearchSelect();                                           // UIDungeonSearchSelectDialog's list
        TickDungeonReward();                                                 // UIDungeonRewardDialog::vfunc_72
        TickClosingPhoto();                                                  // UIDungeonClosingPhotoDialog::vfunc_72 (runs while closed)
        if (guildWatched) Ms2Godot.Net.LiveSession.Instance?.Guilds.Update();   // CGuildManager::FUN_1413b5e80: the guild day change
        if (inventory != null && !inventory.IsClosed) inventory.Process();     // UIInventoryDialog::vfunc_15
        WatchPhoneBag();
        PhoneSkills?.Watch();
        PhoneShop?.Watch(delta);
        PhoneMarket?.Watch(delta);
        WatchPhoneScreen(delta);
        if (ClosetOpen) closet.Process((long)Time.GetTicksMsec());                     // UIClosetDialog::vfunc_72
        if (myInfo != null && !myInfo.IsClosed) myInfo.Process((long)Time.GetTicksMsec());     // UIMyInfoDialog::vfunc_15
        (notice?.Host.Controller as NoticeDialogController)?.Update((uint)Time.GetTicksMsec());     // UINoticeDialog::vfunc_72
        smartPushManager?.Update((uint)Time.GetTicksMsec());     // CSmartPushManager::UpdatePushes (mypc.cpp:2979)
        globalPortal?.Update();                                  // UIGlobalPortalDialog::vfunc_72, open or closed
        recallNotify?.Update();                                  // UIRecallScrollNotifyDialog::vfunc_72
        if (systemMailMovie != null) Ms2Godot.Net.LiveSession.Instance?.SystemMailNotify.Update();   // UISystemMailNotifyDialog::vfunc_72
        TickDtAttend();                                          // UIDTAttendPopup::vfunc_72
        TickDtEvent();                                           // UIDTEventDialog::vfunc_72
        TickSnowman();                                           // UISnowmanEventDialog::vfunc_72
        TickBingo();                                             // UIBingoEventDialog::vfunc_72
        TickRps();                                               // UIRpsEventDialog::RefreshBannerButton
        highlightMenu?.Update();                                 // UIHighlightGameMenu::vfunc_72
        TickGamePadMenu();                                       // UIGamePadMenuDialog::vfunc_72
        popupMenu?.Update();       // UIPopUpMenu::vfunc_15
        optionDialog?.Update();    // UIGameOptionDialog::vfunc_15 (@0x141942bf0)
        if (PartyWindowOpen) party.Process();      // UIPartyDialog::vfunc_15: the vote page's time, the ready marks' deadline
        ugc?.Update();             // CUgcManager::Update: the picked file's refresh
        ugcItemEdit?.Tick();       // UIUGCItemEditDialog vfunc_72: the design list refresh
        TickMeratMarkets();
        TickManufacture();         // UIManufactureDialog and UIManufactureStatus vfunc_72
        if (blueprintCreate is { IsClosed: false } bpc) bpc.Tick();    // UIItemBlueprintCreateDialog vfunc_72: the create button's enable
        if (uploadDialog is { IsClosed: false } upload) upload.Tick();     // UIUGCImageUploadDialog::vfunc_72
        TickBannerDialog();                                                // UIUGCBannerDialog::vfunc_72
        if (guild is { IsClosed: false }) guild.Tick();     // UIGuildDialog::vfunc_72 (@0x1419614e0): UpdateSkillInfo, PurgeExpiredRequests
        alignWidgets?.ProcessPendingLayout();      // the end of UISwfEntityManager::UpdateEntities
        double barPassed = barStepped == 0 ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(barStepped).TotalMilliseconds;
        barStepped = System.Diagnostics.Stopwatch.GetTimestamp();
        playerInfo?.Native?.Step(Ms2Godot.GameClock.Real(delta) * 1000, barPassed);
        playerInfo?.UpdateEffects();      // UIMainPlayerInfo::vfunc_15 (uimainplayerinfo.cpp:625): m_effectManager->Update()
        // Deliberate improvement over UIMainPlayerInfo::vfunc_15 (uimainplayerinfo.cpp:639), which polled on a 200 ms
        // timer: flush queued slot refreshes on the very next frame whenever dirty (0 work when nothing changed).
        if (playerInfo != null && playerInfo.HasPendingSlotRefresh)
            FlushQuickSlotsTimed();
        if (playerInfo != null && Time.GetTicksMsec() - slotRefreshTick >= 200)
        {
            slotRefreshTick = Time.GetTicksMsec();
            playerInfo.ExpirePredictions();         // quick slot edits without an answer show the server's page again (ours)
            inventory?.ExpireMoves();               // bag moves without an answer show the bag again (ours)
        }
        if (!Field.LoadComplete) return;            // the field builds over several frames behind the loading screen
        PrepareWindowArts();
        if (worldLoadPending) WorldLoadComplete();
        if (houseMarkEntry.Due(Field.LoadComplete)) HouseMarksOnEntry();   // the first field's and each move's (HouseMarkEntry)
        if (fieldEnterMoviePending) FieldEnterMovie();
        if (fieldNamePending && !Ms2.Ui.FieldMoveCover.Up && !PhoneWindows.Covers) ShowFieldNameOnEntry();     // ours: a phone's window has the whole screen, the name waits for its end
        if (!minimapOpened && minimap == null && minimapSlot != null && GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents { Portals: not null } mfc) OpenMinimap(mfc);
        if (!questNavigationOpened && questNavigationSlot != null && GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents { Portals: not null } qfc) OpenQuestNavigation(qfc);
        QuestNavigationTick();               // CQuestNavigator FUN_140c99ee0, then UIQuestNavigation::vfunc_15
        StoryTalkTick();                     // CQuestManager::UpdateQuests: FUN_1416d3430, the remote complete talk, each second
        compactPanel.Hidden = !touchUp;      // the controls are up while the field is played: not behind a cover or in a scene
        questGuideSide?.Tick();              // UIQuestGuideDialog::vfunc_15: the queued removals and additions, a rebuild
        minimapSide?.Process(Time.GetTicksMsec());
        upperHudSide?.Process(Time.GetTicksMsec());
        TargetBar?.Process();
        LapenshardShieldBarTick();           // UILapenshardShieldBar::vfunc_15
        KillCount?.Process();                // UIKillCount::vfunc_15: hidden once the combo's window passed
        GuildFlagTooltip?.Process();          // UIGuildFlagTooltip::vfunc_15: kept over its object, else taken down
        ugcCamera?.Tick();                   // UIUGCCameraDialog::vfunc_72: the snapshot two frames after the shutter
        houseMark?.Tick();                   // UIHouseMark::vfunc_15 (@0x14198c900): each mark's place, icon and popup
        TickBirdHead();                      // CConstructionGuideObject::vfunc_53: the guide's item names and UIBirdHead::vfunc_15
        TickHouseDemolish(delta * 1000.0);   // CubeMapInformationService::OnTick's FUN_1410ca170, UIHouseDemolishDialog::vfunc_15
        TickCubePalette();                   // FUN_140ef4330's open test, UIUGCCubePaletteDialog::vfunc_15
        if (homeOpenListPending && hudModel.HasLocalPlayer)
        {
            homeOpenListPending = false;
            ApplyTab2HudVisibility();
            OpenHomeResizeOnEntry();
            if (HomeMenuOpen) Ms2.Ui.Hud.HomeMenuEntry.RefreshOnUgcMap(homeMenu);
            else OpenHomeMenuOnEntry();
            OpenBlueprintMarketOnEntry();
        }
        ActionTooltip?.Process();            // UIActionTooltip::vfunc_15: hidden while busy, else placed
        SystemText?.HideFieldName(PhoneWindows.Covers);
        SystemText?.Process();               // UISystemText::vfunc_15: the timed lines' expiry
        mastery?.Process(Godot.Time.GetTicksMsec());
        CastingBar?.Process();               // UICastingBar::vfunc_15: an expired cast finishes
        GuideEvent?.Process();                // UIGuideEvent::vfunc_15: the arrows, the summary's expiry
        worldMapSide?.Process();             // UIWorldMapDialog::vfunc_72: FlushQueuedTiles
        if (AchieveOpen) achieve.Process();  // UIAchieveDialog::vfunc_15: the trophies a packet named
        StoreTick();                         // UIStoreDialog::vfunc_15
        MailSendTick();
        PhoneGuildTick();
        MailTick();                          // FUN_1408e48f0 and UIMailListDialog::vfunc_15
        RevivalTick();                       // UIRevivalDialog::vfunc_72 and its open on the own death
        SurvivalGameTick();                  // UISurvivalKillLogDialog::vfunc_72
        BlackMarketTick();                   // UIBlackMarketDialog::vfunc_15
        ShopTick();                          // UIShopDialog::vfunc_72
        DailyMissionFrame();
        StampEventFrame();                   // NotifyGameStart's FUN_140ed7f90
        CashAttendTick();                    // UICashAttendDialog::vfunc_15
        VipTick();                           // UIVIPDialog::vfunc_72 & UIVIPGoodsShopDialog::vfunc_72
        PcBangTick();                        // UIPcBangDialog::vfunc_72
        SmartRecommendTick();                // UISmartRecommendNotifyDialog::vfunc_72
        TimeRunTick();                       // UITimeRunEventDialog::vfunc_15
        LongTermAttendFrame();               // UILongTermAttendGiftDialog::SendEventRewardMode27 (NotifyGameStart)
        learningQuest?.Update();             // UILearningQuestDialog::vfunc_72: the new learning quest after MarkDirty
        CommunityTick();                     // UICommunityDialog::vfunc_72
        characterAbility?.Process(Time.GetTicksMsec());     // UICharacterAbilityDialog::vfunc_72: the reset button's time
        if (PerfLog.On) PerfScript();
        if (GatePath != null) GateStep();
        if (FirstUseMode != null) FirstUseStep();
        if (shotDir == null) return;
        if (questShot != null && frames == 200) OpenQuestLog();
        if (questShot != null && frames == 230 && questShot.Length > 2) ClickQuest(questShot[2]);
        if (sysmenuShot >= 0 && frames == 200) Escape();
        if (worldMapShot >= 0 && frames == 200) ToggleWorldMap();
        if (openShot == "mailsend" && frames == 200) OpenMailSendShot();
        if (openShot == "chatemoticon" && frames == 200) OpenChatEmoticon();    // with --chatemoticon-fixture: every pack owned
        if (openShot == "dungeonroom" && frames == 200) ToggleDungeonRoom();
        if (openShot == "inventory" && frames == 200) ToggleInventory();
        if (openShot == "skillbook" && frames == 200) ToggleSkillBook();
        if (openShot is "selectitembox" or "multiopenbox" && frames == 200) OpenSelectItemBoxShot(openShot == "multiopenbox");
        if (openShot == "itempreview" && frames == 200) OpenItemPreview(Ms2.Ui.Items.Item.Create(hudModel.Tables.Items, 11300001, 1), 1);
        if (openShot == "myinfo" && frames == 200) ToggleMyInfo();
        if (openShot == "levelupguide" && frames == 200) ToggleLevelUpGuide();
        if (openShot == "learningquest" && frames == 200) OpenLearningQuest();
        if (openShot == "adventurelevel" && frames == 200) ToggleAdventureLevel();
        if (openShot == "characterability" && frames == 200) ToggleCharacterAbility();
        if (openShot == "mastery" && frames == 200) ToggleMastery();
        if (openShot == "meratmarket" && frames == 200) OpenMeratMarket();
        if (openShot == "famepoint" && frames == 200) OpenFamePointBoard();
        // chapterbook:<id>[:prologue]: the chapter book page as a story quest opens (prologue) or closes (epilogue) it
        if (openShot != null && openShot.StartsWith("chapterbook:") && frames == 200)
        {
            var part = openShot.Split(':');
            // an id with no chapter book row loads an empty page (the client's OnLoadComplete sets nothing): say so
            if (int.TryParse(part[1], out int bookId) && hudModel.Tables.ChapterBooks.Get(bookId) != null)
                ShowChapterBook(bookId, !(part.Length > 2 && part[2] == "prologue"));
            else GD.PushError($"{Flag.UIGEN_OPEN} {openShot}: no chapter book row with that id");
        }
        if (openShot == "fishingbook" && frames == 200) ToggleFishingBook();
        if (openShot == "fieldrewards" && frames == 200) FieldRewardsShot();
        if (openShot == "tokenpocket" && frames == 200) ToggleTokenPocket();
        if (openShot == "changejob" && frames == 200) ToggleChangeJob();
        if (openShot == "randomcoupon" && frames == 200) OpenRandomCoupon(1, 0, 1, "coupon");    // a pick with the first coupon
        if (openShot == "currency" && frames == 200) CurrencyShot();
        if (openShot == "currency" && frames is 215 or 235)
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, $"toast_{frames}.png"));
        }
        if (openShot != null && openShot.StartsWith("gamedictionary") && frames == 200)
        {
            // gamedictionary:<tab>:<text>: as a dictionary text link opens it (OpenTabWithSearch, the first row selected)
            var parts = openShot.Split(':', 3);
            if (parts.Length == 3)
            {
                OpenGameDictionary();
                gameDictionary?.OpenTabWithSearch(int.Parse(parts[1]), parts[2], true);
            }
            else ToggleGameDictionary();
        }
        if (openShot == "achieve" && frames == 200) ToggleAchieve();
        if (openShot == "mail" && frames == 200) ToggleMail();
        if (openShot == "community" && frames == 200) ToggleCommunity();
        if (openShot is "partysearch" or "partysearchregister" or "partysearchmenu" && frames == 200) OpenPartySearchShot();
        if (openShot == "partysearchmenu" && frames == 260) partySearch?.RightClickChiefShot(102);
        if (openShot == "partysearchregister" && frames == 230) OpenPartySearchRegister();
        if (openShot == "partydps" && frames == 200) OpenPartyDpsShot();
        if (openShot is "chatscroll" or "chatend" && frames is 200 or 215 or 280) ChatScrollShot(frames == 200 ? 0 : frames == 215 ? 1 : 2);
        if (openShot == "chatresize" && frames is >= 150 and <= 280) ChatResizeShot(frames);
        if (openShot == "chatitempreview" && frames is 200 or 210 or 225 or 240 or 242 or 270 or 285) ChatItemPreviewShot(frames);
        if (openShot == "chatappend" && frames is >= 150 and <= 290) ChatAppendShot(frames);
        if (openShot == "chathistory" && frames is >= 160 and <= 240) ChatHistoryShot(frames);
        if (openShot != null && openShot.StartsWith("chattab") && frames is >= 150 and <= 280) ChatTabShot(frames, openShot.Contains(':') ? int.Parse(openShot.Split(':')[1]) : 1);
        if (openShot == "chatspace" && frames is >= 150 and <= 190) ChatSpaceShot(frames);
        if (openShot != null && openShot.StartsWith("chatgm") && frames is >= 150 and <= 280) ChatGmShot(frames);
        if (openShot == "queststory" && frames is >= 200 and <= 290) QuestStoryShot(frames);
        if (openShot != null && openShot.StartsWith("chatlog") && frames is >= 150 and <= 280) ChatLogShot(frames);
        if (openShot == "guild" && frames == 200) ToggleGuild();
        if (openShot == "itemenchant" && frames == 200) OpenItemEnchantShot();
        if (openShot == "lapenshard" && frames == 200) OpenLapenshardShot();
        if (openShot == "lapenshardupgrade" && frames == 200) OpenLapenshardShot();
        if (openShot == "lapenshardupgrade" && frames == 212) OpenLapenshardUpgradeShot();
        if (openShot == "itembreak" && frames == 200) OpenItemBreakShot();
        if (guideShot != null && frames == 200)
        {
            // --uigen-guide kind:textId: the pane shows the guide text as its summary, text tip or tutorial balloon
            var parts = guideShot.Split(':');
            int textId = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            switch (parts[0])
            {
                case "summary": GuideEvent?.ShowSummary(1, textId, 20000); break;
                case "tip": GuideEvent?.QueueOrShowTextTip(1, textId); break;
                case "tutorial": GuideEvent?.ShowTutorial(1, textId, true); break;
            }
        }
        if (arrowShot != 0 && frames == 200)
        {
            // --uigen-arrow: the tables' own uiArrowDialog rows — the game menu's inventory button and character info
            // one (guide_tutorial_100.xml events 170 and 200) and the menu group (guide_mapleguide.xml event 60540);
            // the equip lesson's weapon in the open inventory (event 210's keyboard row) and the skill lesson's
            // quick slot (guide_tutorial_10012000.xml event 10012052's row)
            Ms2.Ui.Guide.GuideDialogArrow a = arrowShot switch
            {
                170 => new(170, new(-80, 23, 0), 2, 1, 2, 0, "GameMenuDialog", -1, new[] { "m_menus", "inven", "m_button" }, Array.Empty<string>(), "", 0),
                200 => new(200, new(-80, 23, 0), 1, 1, 3, 0, "GameMenuDialog", -1, new[] { "m_menus", "characterinfo", "m_button" }, Array.Empty<string>(), "", 0),
                60540 => new(60540, new(-20, 0, 0), 2, 1, 5, 0, "GameMenuDialog", -1, new[] { "m_menus", "charactergroup" }, Array.Empty<string>(), "", 0),
                // the mouse-over rows a high level character with no saved progress holds at once (guide_common.xml events
                // 10385, 10740, 10553 and guide_club.xml event 70000): two of them share one control and one text
                10740 => new(10740, new(-20, 0, 0), 2, 1, 5, 0, "GameMenuDialog", -1, new[] { "m_menus", "contentsgroup" }, Array.Empty<string>(), "", 0),
                210 => new(214, new(110, 50, 0), 0, 1, 3191, 0x4e2d, "InventoryDialog", -1, Array.Empty<string>(),
                    new[] { "InventoryDialog", "MyInfoDialog" }, "inventoryItemID", 15000224),
                10012052 => new(10012052, new(-4, 0, 0), 2, 2, 10012053, 0, "MainPlayerInfo", -1, Array.Empty<string>(),
                    Array.Empty<string>(), "myInfoSkillID", 10900031),
                // the item auto-loot lesson (guide_Common.xml event 10011): the inventory's auto-loot button
                10011 => new(202, new(-73, 25, 0), 0, 1, 10011, 0, "InventoryDialog", -1, new[] { "m_itemOption" },
                    new[] { "InventoryDialog" }, "", 0),
                _ => null,
            };
            if (a != null)
            {
                GuideEvent?.AddArrow(a);
                if (arrowShot == 10740)
                    foreach (var (id, group) in new[] { (10382, "contentsgroup"), (10553, "charactergroup"), (70000, "communitygroup") })
                        GuideEvent?.AddArrow(new Ms2.Ui.Guide.GuideDialogArrow(id, new(-20, 0, 0), 2, 1, 5, 0, "GameMenuDialog", -1, new[] { "m_menus", group }, Array.Empty<string>(), "", 0));
                // the tutorial's scene for the two buttons: the pointer over the character group's button opens its
                // dropdown, so the moved entry's place resolves (the mouse-over lesson of event 60540's text)
                if (arrowShot is 170 or 200) HoverGroupDropdown();
                // the equip lesson's scene: the character's bag holds the starter weapon and the inventory is open
                if (arrowShot == 210)
                {
                    var kinds = new Ms2Godot.Net.ItemKinds(assets.Packs);
                    OfflineInventory();
                    offlineBook.Apply(new Ms2.Net.Packets.ItemMessage.LoadTab(kinds.TabOf(15000224),
                        new[] { new Ms2.Net.Packets.EquipItem { Id = 15000224, Uid = 5001, InventorySlot = 1, Amount = 1 } }));
                    OpenInventory();
                }
                // the auto-loot lesson's scene: a level 1 character with the inventory open
                if (arrowShot == 10011)
                {
                    hudModel.Player.Level = 1;
                    OpenInventory();
                }
                // the skill lesson's scene: the lesson's skill sits in the current quick slot page's first slot
                if (arrowShot == 10012052)
                {
                    var keys = new Ms2.Net.Packets.ServerKeyTable();
                    keys.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(0, true, null, 0,
                        new[] { new[] { (0, new Ms2.Net.Packets.QuickSlotEntry(10900031, 0, 0)) } })));
                    hudModel.ServerKeys = keys;
                    playerInfo.OnShortkeyPageNotify(-1, keys.CurrentPage);
                    playerInfo.RebindSlots();
                }
            }
        }
        if (skillShot != null && frames == 200)
        {
            // the shot's character: sub job and level (the capture's Lv 1 Archer is 500,1)
            hudModel.Player.SubJob = skillShot[0];
            if (skillShot.Length > 1) hudModel.Player.Level = skillShot[1];
            ToggleSkillBook();
        }
        if (skillCompactShot != null && frames == 200)
        {
            hudModel.Player.SubJob = skillCompactShot[0];
            if (skillCompactShot.Length > 1) hudModel.Player.Level = skillCompactShot[1];
            ToggleSkillCompact();
        }
        if (shopShot != null && frames == 200)
        {
            hudModel.Player.Mesos = 1_001_000;          // the capture's purse
            OpenInventory();
            OpenShop();
        }
        if (shopShot != null && frames == 210) shop?.PlaceBesideInventory(inventory, inventory != null && !inventory.IsClosed);
        if (shopShot != null && frames == 230) PickShopView(shopShot);
        if (worldMapShot is 1 or 2 && frames == 240) worldMapSide?.SetPendingSearch("Henesys");
        if (worldMapShot == 2 && frames == 260) worldMapSide?.OnCallback("onClickSearchInfo", new object[] { 2000076u });
        if (worldMapShot is 3 or 4 && frames >= 200) MapTipCycles(frames - 200, worldMapShot == 4);
        if (worldMapShot is >= 5 and <= 7 && frames >= 240 && frames <= 280) WorldMapZoomOut(frames - 240);
        if (windowShot != null)
            foreach (var w in windowShot)
                if (frames == w[3]) global::Ms2Godot.ScreenMode.ApplyRequest(new Ms2.Formats.Options.WindowRequest(w[0] == 1, false, w[1], w[2]));
        if (optionShot >= 0 && frames == 200) OpenGameOption(optionShot);
        if (optionCategoryShot >= 0 && frames == 240) PickOptionCategory(optionCategoryShot);
        if (optionScrollShot >= 0 && frames == 250) ScrollOptionPage(optionScrollShot);
        if (sysmenuShot >= 1 && frames == 230) ClickSystemMenu("m_selectChannel");
        if (sysmenuShot >= 2 && frames == 240) ClickSystemMenu("m_channel");
        if (channelLoadFixture == 1 && frames == 240) ClickMovie(minimap, "m_channel");
        if (msgboxShot == 1 && frames == 200) Escape();
        if (msgboxShot == 1 && frames == 230) ClickSystemMenu("m_exitGame");
        if (msgboxShot == 2 && frames == 230) optionDialog?.OpenResetBox();               // the movie's OnInit (Defaults)
        if (msgboxShot == 3 && frames == 230) optionHost?.MessageBox(0x84b, "OnSaveAndCheck");   // OnCloseDialog with a page changed
        if (frames == 250 && messengers.Count > 0) TypeChat(messengers[0], "HelloWorld");
        if (hoverShot != null && frames == 260) Hover(hoverShot);
        if (dragShot != null && frames == 200) { ToggleMyInfo(); ToggleInventory(); }
        if (dragShot != null && frames == 220) PlaceBeside(inventoryMovie, myInfoMovie);
        if (dragShot != null && frames >= 240 && frames <= 270) DragStep(frames - 240);
        if (partyMenuShot != 0 && frames >= 240 && frames <= 244) ShotPartyMenu(partyMenuShot, frames - 240);
        if (damageShot && frames is 282 or 286 or 290 or 294 or 297) ShotDamage(frames);
        if (damageShot && frames is 284 or 288 or 292 or 296 or 299)
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, $"damage_{frames}.png"));
            GD.Print($"damage shot {frames}: {damageText?.Count} numbers");
        }
        if (frameCase != null) { MeasureFrame(delta); return; }
        if (++frames == (worldMapShot is 3 or 4 ? 660 : 300))
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, "hud.png"));
            GetTree().Quit();
        }
    }

    /// <summary>The damage text shot's numbers on the own player: a hit and a critical, exp, meso, then quest exp (queued)
    /// and the first type 3 (quest) item of the 3000000xx ids with its icon; then on a monster target beside the player
    /// (the Monster looks, bUser false) a critical dealt by the player and the player's miss, then the monster's miss and
    /// block and the player's block.</summary>
    void ShotDamage(int frame)
    {
        if (damageText == null) return;
        if (frame is 294 or 297)
        {
            if (GetTree().GetFirstNodeInGroup(Player.Group) is not Node3D p) { GD.PushWarning("damage shot: no player"); return; }
            var monster = new DamageTarget(p, () => p.GlobalPosition + new Vector3(1.6f, 1.6f, 0), false);
            if (frame == 294) { damageText.OnPc(monster, 98765, 1, true, user: false); damageText.OnPlayer(0, 2); }
            else { damageText.OnPc(monster, 0, 2, true, user: false); damageText.OnPc(monster, 0, 3, true, user: false); damageText.OnPlayer(0, 3); }
            return;
        }
        if (frame == 282) { damageText.OnPlayer(-1234, 0); damageText.OnExp(5280, 0); damageText.OnMeso(null, 750); }
        if (frame == 286) { damageText.OnPlayer(-56789, 1); damageText.OnExp(320, 0xc20); damageText.OnExp(40, 0xc21); }
        if (frame == 290)
        {
            var kinds = new Ms2Godot.Net.ItemKinds(assets.Packs);
            for (int id = 30000001; id < 30000400; id++)
                if (kinds.TypeOf(id) == 3) { GD.Print($"damage shot item {id} {kinds.IconPath(id)}"); damageText.OnItem(null, 3, kinds.IconPath(id)); break; }
        }
    }

    /// <summary>
    /// The arrow shots' tutorial scene: the pointer over the game menu's character group button, which opens the
    /// group's dropdown (the movie's own roll-over handler), so the arrow at the moved entry inside it resolves.
    /// </summary>
    bool HoverGroupDropdown(string groupName = "charactergroup")
    {
        if (gameMenuMovie?.Host.Entity is not Ms2.Avm2.Flash.AsContainer root) return false;
        var group = Descendant(gameMenuMovie.Host, root, groupName) as Ms2.Avm2.Flash.AsContainer;
        var button = group?.Children.FirstOrDefault(k => k.InstanceName == "m_button");
        if (button == null) { GD.PushWarning($"arrow shot: no {groupName} button"); return false; }
        var b = group.GetBounds(null);
        for (double y = b.Y; y < b.Y + b.H; y += 2)
            for (double x = b.X; x < b.X + b.W; x += 2)
                for (var t = gameMenuMovie.Player.MouseTarget(x, y); t != null; t = t.Parent)
                    if (t == button) { gameMenuMovie.Player.MouseMove(x + 1, y + 1); return true; }
        GD.PushWarning($"arrow shot: no hit on the {groupName} button");
        return false;
    }

    /// <summary>The first display object named <paramref name="name"/> under <paramref name="o"/> (breadth first).</summary>
    static Ms2.Avm2.Flash.AsDisplayObject Descendant(UiHost h, Ms2.Avm2.Flash.AsDisplayObject o, string name)    {
        var queue = new Queue<Ms2.Avm2.Flash.AsDisplayObject>();
        queue.Enqueue(o);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            // "prop=value" picks the descendant whose AS property has that value (e.g. m_skillID=10500021), else by name
            if (d != o && (name.IndexOf('=') is var eq and > 0
                    ? Ms2.Avm2.Rt.ToString(h.Get(d, name[..eq])) == name[(eq + 1)..]
                    : Ms2.Avm2.Rt.ToString(h.Get(d, "name")) == name)) return d;
            if (d is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) queue.Enqueue(k);
        }
        return null;
    }

    /// <summary>The shot's pointer on a descendant (dotted path of names, each searched under the one before) of the hosted movie with that id,
    /// at a point of its own art.</summary>
    void Hover(string spec)
    {
        var parts = spec.Split(':', 2);
        if (parts[1].StartsWith('@'))       // "@x,y": the pointer at that window point (in the movie's stage units)
        {
            var movie = FindMovies(GetTree().Root).FirstOrDefault(m => m.Host.Id == parts[0]);
            if (movie == null) { GD.PushWarning("hover: no movie " + parts[0]); return; }
            var xy = parts[1][1..].Split(',').Select(float.Parse).ToArray();
            var view = movie.View;
            var p = view != null ? view.GetGlobalTransformWithCanvas().AffineInverse() * new Vector2(xy[0], xy[1]) : new Vector2(xy[0], xy[1]);
            movie.Player.MouseMove(p.X, p.Y);
            return;
        }
        if (!TryHover(parts[0], parts[1])) GD.PushWarning("hover: no hit on " + spec);
    }

    /// <summary>The --worldmap 5/6/7 shots' zoomed-out map, frame <paramref name="f"/> from 240: the pointer onto the map,
    /// then one wheel notch down (a zoom step) every other frame, all the steps (5, 7) or half (6); 7 then presses the
    /// locate button.</summary>
    void WorldMapZoomOut(int f)
    {
        MovieDialog movie = null;
        foreach (var m in FindMovies(GetTree().Root))
            if (m.Host.Id == "uiworldmapdialog") { movie = m; break; }
        if (movie == null) { if (f == 0) GD.PushWarning("worldmap: not open for the zoom-out"); return; }
        int notches = worldMapShot == 6 ? WorldMapZoom.Steps / 2 : WorldMapZoom.Steps;
        if (f == 0) movie.Player.MouseMove(640, 380);
        else if (f % 2 == 0 && f / 2 <= notches) movie.Player.Wheel(-3);
        else if (worldMapShot == 7 && f == 40 && worldMapSide?.LocateButton is { } b)
        {
            var r = b.GetBounds(null);
            movie.Player.Click(r.X + r.W / 2, r.Y + r.H / 2);
        }
        if (f == 40) GD.Print($"worldmap: zoom step {worldMapSide?.Zoom?.Step} scale {worldMapSide?.Zoom?.Scale:0.####} at {worldMapSide?.Zoom?.X:0.#},{worldMapSide?.Zoom?.Y:0.#}");
    }

    /// <summary>The named descendant of the hosted movie with that id, the pointer at the first point of its art the movie's
    /// hit test reaches; false when there is none (a shot can try several).</summary>
    bool TryHover(string movieId, string path)
    {
        var movie = FindMovies(GetTree().Root).FirstOrDefault(m => m.Host.Id == movieId);
        if (movie == null) return false;
        var h = movie.Host;
        object o = h.Entity;
        foreach (var n in path.Split('.'))
            o = o is Ms2.Avm2.Flash.AsDisplayObject p ? Descendant(h, p, n) : null;
        if (o is not Ms2.Avm2.Flash.AsDisplayObject target) return false;
        var b = target.GetBounds(null);
        for (double y = b.Y; y < b.Y + b.H; y += 2)
            for (double x = b.X; x < b.X + b.W; x += 2)
                for (var t = (Ms2.Avm2.Flash.AsDisplayObject)movie.Player.MouseTarget(x, y); t != null; t = t.Parent)
                    if (t == target) { movie.Player.MouseMove(x + 4, y + 4); return true; }
        return false;
    }

    /// <summary>
    /// The --worldmap 3/4 shot: three open/hover/close cycles of the map — a tile's hitarea, then its air taxi icon, so
    /// their tooltips show — closed by the world map key (3: ToggleWorldMap, as M) or the dialog's close button (4: the
    /// movie's m_close, its OnClose), the map opening again between the cycles; the shot (at 660, over the field) is after
    /// the last close, where the closed map's tooltips must not stay on screen.
    /// </summary>
    void MapTipCycles(int at, bool byButton)
    {
        int cycle = at / 140, step = at % 140;
        if (cycle >= 3) return;
        if (step == 0 && at > 0 && !WorldMapOpen) ToggleWorldMap();     // the next cycle's open
        else if (step == 40) { if (!TryHover("uiworldmapdialog", "m_hitarea")) GD.PushWarning($"worldmap: no tile to hover in cycle {cycle}"); }
        else if (step == 55)
        {
            // the air taxi icon: the tile's found taxi, the good taxi, else the cash one
            bool taxi = TryHover("uiworldmapdialog", "m_taxiIcon");
            if (!taxi) taxi = TryHover("uiworldmapdialog", "m_goodtaxiIcon");
            if (!taxi) taxi = TryHover("uiworldmapdialog", "m_cashtaxiIcon");
            if (!taxi) GD.PushWarning($"worldmap: no air taxi icon to hover in cycle {cycle}");
        }
        else if (step == 85)
        {
            if (byButton)
            {
                var movie = FindMovies(GetTree().Root).FirstOrDefault(m => m.Host.Id == "uiworldmapdialog");
                if (movie?.Host.Entity is Ms2.Avm2.Flash.AsDisplayObject root && Descendant(movie.Host, root, "m_close") is { } btn)
                {
                    var b = btn.GetBounds(null);
                    movie.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
                }
                else GD.PushWarning($"worldmap: no close button to click in cycle {cycle}");
            }
            else if (WorldMapOpen) ToggleWorldMap();        // the M key's ToggleDialog(0x4e42)
        }
    }

    /// <summary>
    /// The drag shot, one step a frame, through the window's own input: the pointer onto the source slot, the left button
    /// down, 20 moves to the target slot, the shot drag.png (mid-drag, over the target), then the button up.
    /// </summary>
    void DragStep(int k)
    {
        if (k == 0)
        {
            var parts = dragShot.Split('>', 2);
            string from = parts[0] == "worn" && myInfo != null
                ? myInfo.GetBagSlotBindings(MyInfoController.EquipBag).FirstOrDefault(n => myInfo.WornSlot(n) != null) : parts[0];
            if (from == null || SlotPoint(from) is not { } a || SlotPoint(parts[1]) is not { } b) { GD.PushWarning("drag: no slot for " + dragShot); dragShot = null; return; }
            GD.Print($"drag: {from} -> {parts[1]}");
            (dragFrom, dragTo) = (a, b);
            SendMouse(dragFrom, null);
        }
        else if (k == 5) SendMouse(dragFrom, true);
        else if (k >= 6 && k <= 25) SendMouse(dragFrom.Lerp(dragTo, (k - 5) / 20f), null);
        else if (k == 26)
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, "drag.png"));
        }
        else if (k == 28) SendMouse(dragTo, false);
    }

    /// <summary>The drag shot's layout, as a player would drag the window: <paramref name="beside"/>'s dialog near the left edge and
    /// <paramref name="moved"/>'s right of it, top aligned (both movies share the stage's coordinates).</summary>
    static void PlaceBeside(MovieDialog moved, MovieDialog beside)
    {
        if (moved?.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject m || beside?.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject b) return;
        b.x += 40 - b.GetBounds(null).X;
        var r = b.GetBounds(null);
        var own = m.GetBounds(null);
        m.x += r.X + r.W + 8 - own.X;
        m.y += r.Y - own.Y;
    }

    /// <summary>A window point on the slot bound to <paramref name="binding"/> in any hosted movie (one its hit test reaches).</summary>
    Vector2? SlotPoint(string binding)
    {
        foreach (var movie in FindMovies(GetTree().Root))
            if (Descendant(movie.Host, movie.Player.Stage, "binding=" + binding) is { } target && WindowPoint(movie, target) is { } p)
                return p;
        return null;
    }

    /// <summary>A window point on <paramref name="target"/> in <paramref name="movie"/> that its hit test reaches: the middle
    /// when it hits there, else the first hit on a 2-pixel grid; null when none does.</summary>
    static Vector2? WindowPoint(MovieDialog movie, Ms2.Avm2.Flash.AsDisplayObject target)
    {
        var view = movie.View;
        var r = target.GetBounds(null);
        for (double y = r.Y + 2; y < r.Y + r.H; y += 2)
            for (double x = r.X + 2; x < r.X + r.W; x += 2)
                for (var t = (Ms2.Avm2.Flash.AsDisplayObject)movie.Player.MouseTarget(x, y); t != null; t = t.Parent)
                    if (t == target)
                    {
                        var c = new Vector2((float)(r.X + r.W / 2), (float)(r.Y + r.H / 2));
                        var p = movie.Player.MouseTarget(c.X, c.Y) is Ms2.Avm2.Flash.AsDisplayObject hit && IsUnder(hit, target) ? c : new Vector2((float)x, (float)y);
                        return view != null ? view.GetGlobalTransformWithCanvas() * p : p;
                    }
        return null;
    }

    static bool IsUnder(Ms2.Avm2.Flash.AsDisplayObject o, Ms2.Avm2.Flash.AsDisplayObject ancestor)
    {
        for (; o != null; o = o.Parent) if (o == ancestor) return true;
        return false;
    }

    /// <summary>A mouse event at a window point, through Godot's input (the pointer moved there first): a press or release of
    /// <paramref name="button"/>, or a move when <paramref name="press"/> is null.</summary>
    void SendMouse(Vector2 at, bool? press, MouseButton button = MouseButton.Left)
    {
        Input.WarpMouse(at);
        var mask = button == MouseButton.Right ? MouseButtonMask.Right : button == MouseButton.Middle ? MouseButtonMask.Middle : MouseButtonMask.Left;
        InputEvent e = press is bool down
            ? new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = down ? mask : 0 }
            : new InputEventMouseMotion
            {
                Position = at, GlobalPosition = at,
                ButtonMask = (Input.IsMouseButtonPressed(MouseButton.Left) ? MouseButtonMask.Left : 0)
                             | (Input.IsMouseButtonPressed(MouseButton.Right) ? MouseButtonMask.Right : 0),
            };
        Input.ParseInputEvent(e);
    }

    static IEnumerable<MovieDialog> FindMovies(Node n)
    {
        if (n is MovieDialog { Released: true }) yield break;
        if (n is MovieDialog m) yield return m;
        foreach (var c in n.GetChildren())
            foreach (var x in FindMovies(c)) yield return x;
    }

    /// <summary>The shot's chat: Return focuses the input, then the text is typed into the movie.</summary>
    static void TypeChat((MovieDialog Movie, MessengerController Side) m, string text)
    {
        m.Side.OnKey(MessengerController.DikReturn, false);
        foreach (var ch in text)
        {
            uint code = char.IsAsciiLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : 0u;
            m.Movie.Player.Key(code, ch, true, char.IsUpper(ch), false);
            m.Movie.Player.Key(code, 0, false, false, false);
        }
    }

    /// <summary>MS2_PERF: every movie view in the tree (processed each frame), with whether it is drawn.</summary>
    void PerfViews(int t)
    {
        var list = new List<string>();
        void Walk(Node n)
        {
            if (n is As3View v) list.Add($"{v.Player.Main.Key}{(v.Retired ? " (released)" : v.IsVisibleInTree() ? "" : " (hidden)")}");
            foreach (var c in n.GetChildren()) Walk(c);
        }
        Walk(GetTree().Root);
        PerfLog.Print($"t={t}: {list.Count} movie views in the tree: {string.Join(", ", list)}");
    }

    /// <summary>--frametime: from frame 400 to 700 the frame's delta and Godot's process time; the scroll case wheels the quest list each frame.</summary>
    void MeasureFrame(double delta)
    {
        frames++;
        if (frameCase == "scroll" && frames >= 380 && questLog != null && questLog.Host.Child("m_questList") is Ms2.Avm2.Flash.AsDisplayObject list)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var b = list.GetBounds(null);
            questLog.Player.MouseMove(b.X + b.W / 2, b.Y + b.H / 2);
            questLog.Player.Wheel((frames / 15) % 2 == 0 ? -1 : 1);
            As3View.SpentMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        else if (frameCase == "scroll" && frames >= 380 && questLog != null && questLogSide?.Native is QuestWindow)
        {
            var (x, y) = QuestPoint(questLog, QuestWindow.ListX + QuestWindow.RowWidth / 2, QuestWindow.ListY + 240);
            questLog.Player.MouseMove(x, y);
            questLog.Player.Wheel((frames / 15) % 2 == 0 ? -1 : 1);
        }
        if (frames > 400 && frames <= 700)
        {
            frameDelta.Add(delta * 1000);
            frameProcess.Add(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
            frameMovie.Add(As3View.SpentMs);
            frameTick.Add(As3View.TickMs);
        }
        if (frames == 400) (callsAtStart, interpAtStart) = (Ms2.Avm2.Interp.CompiledCalls, Ms2.Avm2.Interp.InterpretedCalls);
        As3View.SpentMs = 0;
        As3View.TickMs = 0;
        if (frames == 700)
        {
            static string Stat(List<double> v) { var o = v.OrderBy(x => x).ToList(); return $"mean {v.Average():F2} ms p99 {o[(int)Math.Ceiling(o.Count * 0.99) - 1]:F2} ms"; }
            GD.Print($"FRAMETIME {frameCase} {(Ms2.Avm2.Interp.UseOracle ? "interpreter" : "compiled")} bodies={Ms2.Avm2.GeneratedCode.Count} n={frameDelta.Count} frame: {Stat(frameDelta)} | process: {Stat(frameProcess)} | movies: {Stat(frameMovie)} | of it ticks: {Stat(frameTick)} | calls compiled {Ms2.Avm2.Interp.CompiledCalls - callsAtStart} interpreted {Ms2.Avm2.Interp.InterpretedCalls - interpAtStart}"
                + (questLog?.Host.Child("m_questList") is { } ql ? $" | list scrollPosition {questLog.Host.Get(ql, "scrollPosition")} rows {questLog.Host.Get(questLog.Host.Get(ql, "dataProvider"), "length")}" : questLogSide?.Native is QuestWindow { List: var bar } ? $" | list first row {bar.First} rows {bar.Rows}" : ""));
            GetTree().Quit();
        }
    }
}
