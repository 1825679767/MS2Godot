using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Guide;
using Ms2Godot.Flow;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Contracts;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The opt-in live mode: the login, character list, select and field entry run against a real server instead of the offline
/// stubs. The launcher's Connect picks the login server (<see cref="UseServer"/>); the command line's --ip and --port (the Lith launcher's own arguments, <see cref="LaunchArgs"/>) override it
/// and starts the live mode without the launcher, and MS2_LIVE_ACCOUNT (user:password) overrides the id and password typed
/// in the client's login dialog. Offline stays the default and nothing here runs then. MS2_LIVE_AUTO=1 drives the screens
/// by itself (first character, no input), for a headless run. The transports only queue packets on their network thread;
/// this node drains them in _Process.
/// </summary>
public partial class LiveSession : Node
{
    static string launchHost;
    static int launchPort;

    /// <summary>The in-client launcher's picked login server; the command line's --ip/--port override it at login time.</summary>
    public static void UseServer(string host, int port) { launchHost = host; launchPort = port; }
    /// <summary>For a check.</summary>
    internal static string UsedHost => launchHost;
    /// <summary>
    /// The command line the game was started with: the engine's own arguments and the user arguments (after "--"). The Lith launcher's
    /// form (<c>1234 --ticket=.. --ip=.. --port=..</c>) is read from either: an exported exe takes it as is (OS.GetCmdlineArgs), and
    /// a project run through the editor binary needs it after "--" (OS.GetCmdlineUserArgs). Parsed once per call; the ticket is never logged.
    /// </summary>
    public static Ms2.Net.LauncherArgs LaunchArgs() => Ms2.Net.LauncherArgs.Parse(OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToArray());

    /// <summary>A server's address for a log line: not told while streaming, a console window can be in the picture too.</summary>
    static string ShownAddress(string address) => Ms2.Formats.Options.StreamerMode.ServerAddress(address, Settings.StreamerMode);
    static string ShownEndpoint(string host, int port) => ShownAddress(GameClient.EndpointText(host, port));

    /// <summary>Drops the launcher's server, so a later start does not inherit it.</summary>
    public static void ClearServer() { launchHost = null; launchPort = 0; }

    /// <summary>The address from --ip/--port when it starts the live mode without the in-client launcher (with --ticket or MS2_LIVE_ACCOUNT); null otherwise.</summary>
    public static string CommandLineLogin
    {
        get
        {
            var a = LaunchArgs();
            if (a.Problem != null) { WarnArgs(a); return null; }
            return Ms2.Ui.Launch.LaunchRoute.LiveAddress(a, TestHooks.Env(Hook.LIVE_ACCOUNT));
        }
    }

    static string warnedArgs;
    /// <summary>Names the problem with the launcher arguments once; never the values (the ticket is a credential).</summary>
    static void WarnArgs(Ms2.Net.LauncherArgs a)
    {
        if (warnedArgs == a.Problem) return;
        warnedArgs = a.Problem;
        GD.PushWarning("live: launcher arguments ignored, " + a.Problem);
    }

    public static bool Enabled => CommandLineLogin != null || (!string.IsNullOrEmpty(launchHost) && launchPort > 0);

    /// <summary>CNetworkService::IsConnected for the login scene: the login connection is open.</summary>
    public bool LoginConnected => login is { Session: not null, IsClosed: false };
    public static LiveSession Instance { get; private set; }
    /// <summary>A live session is running: the field's offline npcs, mobs and portal walking stay off; the server's replace them.</summary>
    public static bool Active => Instance != null;

    /// <summary>The other players' enchant glow after the option changed (the own player's goes through PlayerLook).</summary>
    public int RefreshRemoteEnchantGlows(bool on) => remote?.RefreshEnchantGlows(on) ?? 0;

    readonly byte[] machine = new byte[16];
    TcpTransport login, game;
    Func<bool> inGame;
    long accountId;
    GameEntry entry;
    string host;
    int selfObject = -1;     // the own FieldAddUser object id
    /// <summary>StateWaitingSelect's id, which OnUserBattle leaves the emotion alone in.</summary>
    const int StateWaitingSelect = 0xe;

    /// <summary>The own player's battle stance flag (FieldAddUser.InBattle and OnUserBattle 0x2F).</summary>
    public bool SelfInBattle { get; private set; }
    byte syncNumber;         // CNetworkService::OnSyncNumber: the number UserSync carries
    Player player;           // the own player, once the field is built

    /// <summary>
    /// MyPC::vfunc_137's vfunc_59(0xc) on the body (<see cref="Player.EnterDead"/>): StateDead::vfunc_4's revive-in-place case
    /// for a field with HasAutoRevivalType1 plays MODEPVP_DEAD entry ShadowWorldAutoReviveDeadAction (clientconstants +0xd248,
    /// default 1); a PvP point (<see cref="OwnPvp"/>) revives in place too, with the team as the entry
    /// (<see cref="Ms2.Ui.Skills.PvpInfo.DiesInPlace"/>).
    /// </summary>
    void OwnDeathState()
    {
        if (Me.Dead || Me.State == 0xc) { ClearQuestUserFind(); ReleasePc.Clear(); }
        if (player == null || !IsInstanceValid(player) || Me.State != 0xc) return;
        bool inPlace = false; int anim = 1;
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            bool field = FieldId is int id && FieldData.FindById(packs, id)?.HasAutoRevivalType1 == true;
            inPlace = OwnPvp.DiesInPlace(field, field ? FieldContents.Constants(packs).Int("ShadowWorldAutoReviveDeadAction", 1) : 1, out anim);
        }
        catch (Exception ex) { GD.PushWarning($"death state: {ex.Message}"); }
        bool entering = player.State != Player.MoveState.Dead;
        player.EnterDead(inPlace, anim);
        // StateDead::vfunc_4 runs only when the body took the state: a body that refused it (vfunc_59 refused) runs no MyPC block
        entering &= player.State == Player.MoveState.Dead;
        // StateFishing::vfunc_5 (statefishingdata.cpp:226-231): the local pc leaving the fishing state while fishing sends mode 1
        if (entering) FishingStop();
        // the MyPC block (statedead.cpp:155-167): the revive in place plays dead_Start_MyPC_PvP (CommonResource +0x278,
        // kept in m_nEffect and stopped by StateDead::vfunc_5, see StopDeathEffect), the normal death dead_Start_MyPC (+0x280),
        // inserted once (no id kept)
        if (entering) { if (inPlace) StartDeathEffect(); else PlayOwnCommonEffect(DeathEffectKey); }
        // the same block's last step (statedead.cpp:171-172): guide trigger 8 (DarkTombStone) when the revival is blocked
        if (entering) guide?.OnOwnDeathEntered(OwnRevivalBlocked);
        // StateDead::vfunc_4's normal branch (statedead.cpp:143-145): PC::FUN_14165cac0 builds the tomb on entering
        if (entering && !inPlace && triggerField != null && IsInstanceValid(triggerField) && fieldBuilder != null)
        {
            if (Tomb != null && IsInstanceValid(Tomb)) Tomb.QueueFree();
            var body = player;
            Tomb = Movement.PlayerTombstone.Build(triggerField, triggerField.Packs, fieldBuilder, body,
                () => body.State == Player.MoveState.Dead, OwnRevivalBlocked, Me.SeenDying, TombGemOf(selfObject),
                cubes: FieldCubeCells());
        }
    }
    /// <summary>StateDead's kept revive-in-place effect (m_nEffect, statedead.cpp:155-160) and the layer it is of.</summary>
    readonly Ms2.Ui.KeptEffectHandle deathEffect = new();
    /// <summary>The kept death effect's id, 0 for none (for the live checks).</summary>
    internal int DeathEffectId => deathEffect.Id;
    /// <summary>The kept death effects stopped by the state's exit (for the live checks).</summary>
    internal int DeathEffectsStopped;

    /// <summary>StateDead::vfunc_4's revive branch (statedead.cpp:155-160): dead_Start_MyPC_PvP started at the own pc (SetActor,
    /// kind 1) and kept as m_nEffect.</summary>
    void StartDeathEffect()
    {
        if (player == null || !IsInstanceValid(player) || player.Visual == null) return;
        string path;
        try { path = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(DeathEffectInPlaceKey); }
        catch (Exception ex) { GD.PushWarning($"common effect {DeathEffectInPlaceKey}: {ex.Message}"); return; }
        if (string.IsNullOrEmpty(path)) return;
        OwnEffectsPlayed?.Invoke(path);
        deathEffect.Start(SpawnKeptEffect(path, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc), remote?.KeptEffectScope);
        if (LiveCheck) GD.Print($"live: death effect {path}{(deathEffect.Id == 0 ? " did not spawn" : $" kept {deathEffect.Id}")}");
    }

    /// <summary>StateDead::vfunc_5 (@0x1417c29b0, statedead.cpp:179-181): the kept effect stopped, when it is of the field it was
    /// started in (a field move has dropped it already).</summary>
    void StopDeathEffect()
    {
        int id = deathEffect.Id;
        if (deathEffect.Stop(remote?.KeptEffectScope, StopKeptEffect))
        {
            DeathEffectsStopped++;
            if (LiveCheck) GD.Print($"live: death effect {id} stopped");
        }
    }
    /// <summary>CommonResource keys of StateDead's own effects (+0x278 m_strDeadStartMyPCPvP, +0x280 m_strDeadStartMyPC) and of
    /// OnRevivalConfirm's (+0x358 m_strEffectResolvePanelty).</summary>
    public const string DeathEffectInPlaceKey = "dead_Start_MyPC_PvP", DeathEffectKey = "dead_Start_MyPC", RevivalPenaltyEndKey = "EFFECT_RESOLVE_PANELTY";
    /// <summary>The own tombstone (PC m_spFC8) while it stands, else null or a freed node.</summary>
    public Movement.PlayerTombstone Tomb { get; private set; }
    /// <summary>The hit sound pick before the field's layers exist (the tomb is a field object, so not reached in practice).</summary>
    static readonly Func<uint> NoHitSoundRand = () => 0u;
    ModelBuilder fieldBuilder;          // the field build's model builder, for the tomb
    /// <summary>The own buffs' IsDisableRevivalHere, set by the HUD that holds the buff list; false without one.</summary>
    public Func<bool> BuffsDisableRevival = () => false;
    /// <summary>PC::IsRevivalBlocked (pc.cpp:2009) for the own player.</summary>
    public bool OwnRevivalBlocked => Me.RevivalBlocked || BuffsDisableRevival();
    /// <summary>The Revival mode 3 packets sent for the own pet (for the live checks).</summary>
    internal int PetRevivesSent;
    /// <summary>StateSummonRevive's read of the pet's owner (statesummon.cpp:808): PC::IsDead and PC::IsRevivalBlocked, known for the
    /// own pc only (<see cref="Me"/>); another owner reads as not dead.</summary>
    internal (bool Dead, bool Blocked) PetOwnerState(int ownerObjectId) =>
        ownerObjectId != 0 && ownerObjectId == Me.ObjectId ? (Me.DeathOnlyStates, OwnRevivalBlocked) : (false, false);
    /// <summary>StateSummonRevive::vfunc_3's packet (statesummon.cpp:810-813): Revival mode 3 with the pet's object id.</summary>
    internal void SendPetRevive(int petObjectId)
    {
        PetRevivesSent++;
        if (LiveCheck) GD.Print($"live: pet revive sent for pet object {petObjectId} (count {PetRevivesSent})");
        Send(new Ms2.Net.Packets.PetRevivalRequest(petObjectId));
    }
    /// <summary>The own body's <see cref="Player.DeadFlag"/> follows MyCharacter.DeathOnlyStates (PC::vfunc_124, pc.cpp:1199)
    /// after each packet: the own FieldAddUser with no health, DeadUser, Revival and the health stat move it.</summary>
    void SyncDeadFlag()
    {
        if (player != null && IsInstanceValid(player)) player.DeadFlag = Me.DeathOnlyStates;
    }
    RemoteLayer remote;      // the other players and npcs, once the field is built
    DropLayer drops;         // the dropped items and meso, once the field is built
    /// <summary>The "get" action key is held (set by the HUD's key tracking); the drop layer asks it each frame.</summary>
    public bool PickupKeyHeld;

    /// <summary>A drop the pickup key would take now lies in reach (<see cref="DropLayer.KeyPickInReach"/>).</summary>
    public bool DropInReach => drops?.KeyPickInReach() == true;
    readonly FieldEntry fieldEntry = new();   // RequestFieldEnter: the current entry and its one ResponseFieldEnter
    public bool Busy { get; private set; }
    /// <summary>The last create the server refused (null after a create that went through).</summary>
    /// <summary>The account's character limit from CharMaxCount 0xB8 (DAT_1439f4a84); 0 until the server sent it.</summary>
    public int CharacterLimit;
    /// <summary>CharMaxCount's second value (DAT_1439f4a88): the character list's row count (RefreshLobby's maxRow,
    /// uicharacterlistdialog.cpp:1352); 0 until the server sent it.</summary>
    public int CharacterRows;
    /// <summary>The last character list's EndList flag (m_1e8, OnCharacterListPacket mode 4): the game start checks the
    /// name first (<see cref="Ms2.Ui.InvalidNameRename"/>).</summary>
    public bool CheckNames;
    /// <summary>The lobby's login notice flag (CGameRule::IsLoginNoticeOn): the GameEvent packets of the login connection, the ones before
    /// the list's end (<see cref="LoginOutcome.GameEvents"/>) and the ones the lobby pump reads after it.</summary>
    public readonly Ms2.Ui.LoginNoticeEvents LoginNotice = new();
    /// <summary>The lobby map (CGameRule m_lobbyMap and CSceneStateMulti m_nServerTime): the GameEvent packets of the login connection,
    /// fed like <see cref="LoginNotice"/>, and the SyncWorld time the lobby pump reads. The select and create scenes take its map.</summary>
    public readonly Ms2.Ui.LobbyMapEvents LobbyMap = new();
    /// <summary>The character limit of a running game event, fed like <see cref="LoginNotice"/>; the list's Create button asks it.</summary>
    public readonly Ms2.Ui.CharacterCountEvents CharacterCount = new();
    /// <summary>CTrafficOptimizer: the record limits a TrafficOptimizer game event sets (the own pc, mount and guide syncs).</summary>
    public readonly Ms2.Ui.TrafficOptimizerEvents TrafficOptimizer = new();
    /// <summary>GameEventConstructShowItem: the cube palette boxes (menus) the events hold.</summary>
    public readonly Ms2.Ui.ConstructShowItemEvents ConstructShowItems = new();
    /// <summary>DAT_143ab2a30 (uicharacterlistdialog.cpp:900,1105,1113; storeslot.cpp:454,480): whether the account
    /// currently has character <paramref name="characterId"/> on the live character list. Returns true when the list is
    /// empty (offline or mid-return to character select) so a living alt is never falsely treated as deleted.</summary>
    public bool AccountHasCharacter(long characterId)
    {
        var list = Session.Characters;
        if (list == null || list.Count == 0) return true;
        for (int i = 0; i < list.Count; i++)
            if (list[i].User.CharacterId == characterId) return true;
        return false;
    }
    /// <summary>The quest state the quest packets build (live only; the quest log reads it, offline it stays empty).</summary>
    public readonly QuestBook Quests = new();
    /// <summary>CPartyManager's party from the party packets (0x53); live only.</summary>
    public readonly PartyBook Party = new();
    /// <summary>TSingleton&lt;CBattleRecordManager&gt; (ms2.cpp:2031): the DPS meters' tallies, fed by the damage records, the exp and
    /// meso packets, with the party's member records. A field pet's damage goes to its owner (the tracker's FieldAddPet owners);
    /// the chaos group runs in a dungeon room whose row has chaosDamageMeter.</summary>
    public readonly BattleRecordManager BattleRecords = new();
    // the battle records' lookups, made once rather than per SkillDamage packet
    Func<int, bool> objectInField, isRegionSkill;
    /// <summary>CPet::GetOwnerId of a pet of the field (WorldService::FindPetById), 0 for any other object.</summary>
    public int PetOwnerOf(int id) => remote?.Tracker.PetOwnerOf(id) ?? 0;
    /// <summary>The field's npc models not built yet (<see cref="NpcLayer.ModelsQueued"/>).</summary>
    public int NpcModelsQueued => remote?.NpcModelsQueued ?? 0;

    bool ObjectInField(int id) => remote?.Tracker.HasObject(id) ?? (id == selfObject);
    /// <summary>FindPCById's test: a player object in the field (the own one before the tracker is made).</summary>
    bool PcInField(int id) => remote?.Tracker.HasActor(id) ?? (id == selfObject);
    /// <summary>DAT_143ab2884: the dungeon room id of the last field entry (FUN_140930ba0 of RequestFieldEnter's fifth int).</summary>
    int dungeonRoomId;
    /// <summary>DAT_143ab2884: the dungeon room id of the field entered (0 outside a dungeon).</summary>
    public int DungeonRoomId => dungeonRoomId;
    /// <summary>DungeonRoomTable::GetRoom over the HUD's room table; null before the HUD sets it or without the row.</summary>
    public Func<int, Ms2.Formats.World.DungeonRoomData> DungeonRoomOf;

    /// <summary>CubeMapInformationService::FUN_1410d0310: the cube map's values and the home option rows go together (<see cref="Ms2.Ui.HomeOptionRows.ResetService"/>).</summary>
    void ResetCubeService() => HomeRows.ResetService(fieldEntry.CubeMap);

    /// <summary>The cut scene movie pane's state (UICutSceneMovie 0x4e7e): the Trigger UI's start and stop reach it, its skip sends the exit.</summary>
    public Ms2.Ui.Hud.CutSceneMovie Movie { get; }

    /// <summary>The cut scene cinematic pane's state (UICutSceneCinematic 0x4e52): the Cinematic packet drives it.</summary>
    public Ms2.Ui.Hud.CutSceneCinematic Cinematic { get; } = new();

    public LiveSession()
    {
        HomeRows = new Ms2.Ui.HomeOptionRows(fieldEntry.CubeMap);
        InitDungeonRecords();
        Movie = new Ms2.Ui.Hud.CutSceneMovie(Send) { SoundFade = Ms2Godot.FieldAudio.CutSceneSoundFade, Layers = Ms2Godot.Ui.MovieLayerHost.Layers, AutoFindPause = () => AutoFind.Pause(), AutoFindResume = () => autoFind?.Resume(), TalkToNearestNpc = () => World.FieldContents.Current?.TalkToNearestNpc(), CutSceneHoldsKeys = () => Cinematic.KeyMode };
        fieldEntry.CubeServiceCleared += ResetCubeService;   // FUN_1410b76a0 at each field teardown (worldservice_1.cpp:10015)
        CubeSelection = new Ms2.Ui.Hud.CubeSelection(() => CraftHolder);
        Vibrates.Cells = FieldCubeCells;   // a cube vibrate object's Transparency goes with its cube
        CubeCraft.CurrentItemSelected += CubeSelection.CraftItemSelected;
        CubeCraft.CubeTurning = key => triggerField != null && IsInstanceValid(triggerField) && triggerField.PlacedCubes?.IsTurning(key) == true;   // CCubeMotionManager::FUN_14115b500 (cubecraft_2.cpp:1094-1096)
        CubeCraft.RegionCn = GameOptions.RegionCn;
        CubeCraft.Scales = () => triggerField != null && IsInstanceValid(triggerField) ? triggerField.PlacedCubes?.Scales : null;
        Party.BattleRecords = BattleRecords;
        Party.PreloadPlayer += PreloadPlayer;
        WireCashMarket();
        TrafficOptimizer.MapTypeOf = id => FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id)?.MapType;   // CFieldData::FindField
        ConstructShowItems.Table = () => Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CubeCategories;   // UGCCubeCategoryTable, the palette's menus
        Wedding.FieldId = () => FieldId ?? 0;   // WeddingManager::OnInvitationTicket (weddingmanager.cpp:260): GetFieldId and FUN_14092f660
        Wedding.NoServerChannel = () => serverChannel == 0;
        Wedding.IsEnabled = WeddingFeature;                     // IsWeddingEnabled (weddingproxy.cpp:474)
        Wedding.InvitationMaxCount = () => Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).WeddingInvitationMaxCount;   // GetWeddingInvitationMaxCount (weddingproxy.cpp:724)
        Wedding.GmGrade = () => Me.User?.GmGrade ?? 0;           // CollectTickets' GM check (weddingmanager.cpp:906)
        HeldItem.Changed += () => RedressOwn();   // FUN_14165f1f0: vfunc_127 / vfunc_128 put the held item on or take it off (pc.cpp:3443, :3453)
        Cinematic.Talking = () => IsTalking();   // SetCinematicKeyMode on: UITalkManager::GetTalking, then SendNpcTalkMode0
        Cinematic.EndTalk = EndTalk;
        Cinematic.StopPlayer = () => { if (player != null && IsInstanceValid(player)) player.ZeroMotion(); };   // UISceneGameCinematicCutScene::vfunc_48 (uiscenegame.cpp:778)
        Cinematic.ResetActionKey = () => InteractObjects?.OnCastingCancelled();   // UICutSceneCinematic::SkipCinematic (uicutscenecinematic.cpp:486-487)
        TriggerEditor.SendClose = id => Send(new Ms2.Net.Packets.FunctionCubeTriggerEditorCloseRequest(id));   // uitriggereditordialog.cpp:191-199
        FieldProperties.UserTagSymbolApplied += () => remote?.RefreshFieldSymbols();   // FieldPropertyUserTagSymbolCli::vfunc_4
        FieldProperties.HideMyPCApplied += OnHideMyPC;   // FieldPropertyHideMyPCCli::vfunc_4 / vfunc_5
        FieldProperties.LockMyPCApplied += OnLockMyPC;   // FieldPropertyLockMyPCCli::vfunc_4 / vfunc_5
        FieldProperties.WeatherApplied += OnWeatherPropertyChanged;   // FieldPropertyWeatherCli::vfunc_4 / vfunc_5
        WatchFieldEffectEvents();   // GameEventFieldEffect OnStart / vfunc_6: the current field's area effect
        FieldProperties.LocalCamerasChanged += OnLocalCamerasChanged;   // FieldPropertyEnableLocalCameraCli::vfunc_4 / vfunc_5
        BattleRecords.CharacterIdOf = id => remote?.Tracker.CharacterIdOf(id) ?? (id == selfObject ? CharacterId : 0);
        BattleRecords.NpcClassOf = id => remote?.NpcClassOf(id) ?? 0;
        BattleRecords.PetOwnerOf = id => remote?.Tracker.PetOwnerOf(id) ?? 0;
        // battlerecordmanager.cpp:188: the room id set, its row found, and the row's chaosDamageMeter
        BattleRecords.ChaosRoomMeter = () => dungeonRoomId != 0 && DungeonRoomOf?.Invoke(dungeonRoomId) is { ChaosDamageMeter: true };
        LongTermAttends.Started += _ => SendEventBox(new Ms2.Net.Packets.LongTermAttendSyncRequest());   // GameEventLongTermAttendGiftCli::OnStart (gameeventcli.cpp:1191): EventReward 0x1b
        AutoEquip.FeatureEnabled = AutoEquipFeature;
        WireMe();
        WireGuideItemListeners();
        Items.Added += RequestUgcItemIcon;
        Items.Updated += RequestUgcItemIcon;
        Items.Hold = Furnishing.Hold = Pets.Inventory.Hold = CubeNotices;
    }

    /// <summary>
    /// CItem::ReadFromStream (item.cpp:2672-2686): an item read with a UGC look whose local path is set starts its downloads,
    /// CUgcManager::DownloadItemLook (@0x141883df0) then the icon (<see cref="Ms2.Ui.UgcProductIcons.AskRead"/>). Here the
    /// icon download (the look is EquipApplier's when worn); the icon then shows through CItem::GetIconPath
    /// (<c>Item.GetIconPath</c>) after the bag and quick slots refresh on <see cref="Ms2.Ui.UgcProductIcons.Ready"/> (HudScene).
    /// The worn lists are asked with the own field entry (<see cref="Ms2.Ui.UgcProductIcons.AskWorn"/>).
    /// </summary>
    static void RequestUgcItemIcon(EquipItem it) => ProfileImageService.ProductIcons.AskRead(it);

    void WireMe()
    {
        // the own put-on of the auto-equip's pending item and the own take-off's exclusion (OnItemPutOn :3125, MyPC::vfunc_128)
        Me.OwnItemPutOn += OwnPutOnAutoEquip;
        Me.OwnItemTakenOff += ExcludeOwnTakenOff;
        Me.EquipChanged += MarkQuestItemsDirty;   // the item events' put on / off (CQuestManager vfunc_21, vfunc_22)
        Me.EquipChanged += OwnSetItemsChanged;    // the set refresh's mark when a worn model is loaded or taken off
        ownSetName.Effects = OwnSetEffectHost();
        Me.PreviewWornReplaced += RedressOwnFromPreview;   // Customize::Equipment::Equip / Unequip / Restore (customize.cpp:1287,1326,522 -> PC::vfunc_127 / vfunc_128)
        Me.WornReshaped += ReshapeOwn;                     // the item controllers' write (itemcustomizecontroller_1.cpp, _2.cpp)
        Me.HiddenSlotsChanged += RedressOwnFromPreview;    // Customize::Equipment::HideSlot / ShowSlot (customize.cpp:1373-1399 -> CEquipment::FUN_1411e75f0)
        // the server's state change (a death included) leaves the running interaction, react or ride summon state
        Me.StateEntered += st => InteractKey.LeaveForServerState(st, InteractObjects, InteractNpcs, reactState, summonCast);
        Me.StateEntered += LeaveRecallForServerState;
        Me.StateEntered += LeaveAutoInteractionForServerState;
        Me.StateEntered += LeaveHomemadeForServerState;
        Me.StateEntered += EnterOwnStateExit;   // a server state the body has no move state for runs the client's own exit
        // PCBase::vfunc_59 (pcbase.cpp:1107-1110): a riding pc hands every state to its ridee and stays in StateRide
        Me.RidesRidee = () => player != null && IsInstanceValid(player) && player.Mount != null;
        Me.Dying = () => PcDied(OwnPvp);   // PC::vfunc_137's PvP slow motion for the own pc (pc.cpp:4601-4605)
        ownStateExit.TalkUp = OwnTalkUp;
        ownStateExit.OwnBalloonActive = OwnBalloonActive;
    }

    /// <summary>OnLevelUp's own part (scenestategame.cpp:9565): the auto-equip of the level's items.</summary>
    void AutoEquipOnLevelUp(int level)
    {
        AutoEquip.OnLevelUp(level);
        if (LiveCheck)
            GD.Print($"live: auto-equip level {level}: on {AutoEquip.IsAutoEquipEnabled}, pending {AutoEquip.PendingItem}, queued {AutoEquip.QueuedCount}");
    }

    /// <summary>MyPC::vfunc_128 (mypc.cpp:4903): an item with a model preset the own PC took off is excluded from the auto-equip.</summary>
    void ExcludeOwnTakenOff(long uid)
    {
        AutoEquip.ExcludeFromAutoEquip(uid);
        if (LiveCheck) GD.Print($"live: auto-equip excluded uid {uid} (taken off), {AutoEquip.ExcludedUids.Count} excluded");
    }

    /// <summary>OnItemPutOn for the own PC (scenestategame.cpp:3125-3138): the pending item put on clears it, and the HUD shows
    /// the notice and closes the bind box.</summary>
    void OwnPutOnAutoEquip(EquipItem item)
    {
        if (!AutoEquip.OnOwnPutOn(item.Uid)) return;
        if (LiveCheck) GD.Print($"live: auto-equip put on {item.Id} uid {item.Uid}");
        AutoEquipPutOn?.Invoke(item.Id);
    }

    /// <summary>The own pc's exit from a state the server put it into (Ms2.Ui.OwnStateExit), with no move state of the body.</summary>
    readonly Ms2.Ui.OwnStateExit ownStateExit = new();

    /// <summary>The live run's count of server states entered and the exit time the last one started with (seconds, below 0
    /// none, 0 at once).</summary>
    internal int ServerStatesEntered;
    internal double ServerStateExitLeft;
    internal int OwnStateExitRunning => ownStateExit.State;
    /// <summary>The sequence the running own state plays on the body (null none).</summary>
    internal string OwnStatePlayed => ownStateExit.Played;
    internal bool OwnStatePlayedLoops => ownStateExit.PlayedLoops;
    /// <summary>The sequence the last fresh entry of a state run here asked for (a state left on its entry frame shows it
    /// for no frame, as the client's next update leaves it).</summary>
    internal string OwnStateEnterPlayed;

    /// <summary>The live run's raw UserState (OnUserState: i32 object id, u8 state) for the own pc, as the server's debug
    /// packet command takes it: each byte in hex, the opcode first.</summary>
    /// <summary>A ResponseRide for the own pc as the server's debug packet command takes it (hex bytes): mode 0 with a
    /// RideOnAction of type 0 (ride id, the mount's object id, and KMS's flag byte), or mode 1 with a plain RideOffAction.</summary>
    /// <summary>
    /// A Guild packet the server's debug packet command sends back (the live check of the name tags' guild line):
    /// 0x4d (FUN_1413c7700) the name and the guild name, 0x4e (FUN_1413c7810) the name, 0x22 (OnPacketGuildRenamed)
    /// the guild name; <paramref name="mode"/> is the KMS mode, sent as this region's.
    /// </summary>
    internal string GuildTagBytes(byte mode, string name, string guildName)
    {
        byte wire = mode;
        if (game.Profile.IsGms2)
            foreach (var (w2, kms) in GuildModes.Gms2Receive) if (kms == mode) { wire = w2; break; }
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.Guild));
        w.WriteByte(wire);
        if (mode != 0x22) w.WriteUnicodeString(name ?? "");
        if (mode != 0x4e) w.WriteUnicodeString(guildName ?? "");
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>The guild line another player's tag shows (null when no player of that name is here). The live check's view.</summary>
    internal string RemoteTagGuild(string name) => remote != null && IsInstanceValid(remote) ? remote.ShownGuild(name) : null;

    internal string OwnRideBytes(bool on, int rideId, int mountObjectId)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.ResponseRide));
        w.WriteByte(on ? (byte)0 : (byte)1);
        w.WriteInt(Me.ObjectId);
        w.WriteByte(0);
        if (on)
        {
            w.WriteInt(rideId);
            w.WriteInt(mountObjectId);
            if (!game.Profile.IsGms2) w.WriteBool(false);
        }
        else w.WriteByte(0);
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    static string Hex(IEnumerable<byte> b) => string.Join(" ", b.Select(x => x.ToString("X2")));
    static void Op(List<byte> b, ushort op) { b.Add((byte)op); b.Add((byte)(op >> 8)); }
    static void I32(List<byte> b, int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 24)); }
    static void Narrow(List<byte> b, string s) { b.Add((byte)s.Length); b.Add((byte)(s.Length >> 8)); b.AddRange(System.Text.Encoding.ASCII.GetBytes(s)); }
    static void Unicode(List<byte> b, string s) { b.Add((byte)s.Length); b.Add((byte)(s.Length >> 8)); b.AddRange(System.Text.Encoding.Unicode.GetBytes(s)); }

    /// <summary>The live run's raw NpcNotice (the layout OnNpcNotice reads, scenestategame.cpp:9145-9215): mode 0 an announce
    /// of <paramref name="text"/> for <paramref name="ms"/>; mode 3 a talk side popup (kind 0) with the illustration
    /// <paramref name="icon"/>, as the Maple2 server writes an npc AI's sidePopup node (no name, voice or sound here).</summary>
    internal string NpcNoticeBytes(byte mode, string text, int ms, string icon = "")
    {
        var b = new List<byte>();
        Op(b, game.Profile.Number(Ms2.Net.Inbound.NpcNotice)); b.Add(mode);
        if (mode == 0) { Unicode(b, text); I32(b, ms); }
        else { b.Add(0); I32(b, ms); Narrow(b, ""); Narrow(b, icon); Narrow(b, ""); Narrow(b, ""); Unicode(b, text); }
        return Hex(b);
    }

    /// <summary>The live run's raw NpcRide (the layout OnNpcRide and CNpc::FUN_141092c50 read): i32 npc object id, u8 mode, then
    /// mode 0 an i64 accumulated damage, mode 1 the owner's i32 object id.</summary>
    internal string NpcRideBytes(int npc, byte mode, long value = 0)
    {
        var b = new List<byte>();
        Op(b, game.Profile.Number(Ms2.Net.Inbound.NpcRide)); I32(b, npc); b.Add(mode);
        if (mode == 0) { I32(b, (int)value); I32(b, (int)(value >> 32)); }
        else if (mode == 1) I32(b, (int)value);
        return Hex(b);
    }

    /// <summary>The live run's raw guild join request for the own guild: one that arrived (KMS 0x2d, GMS2 45: the
    /// CGuildJoinRequestForGuild fields, GMS2 in the upstream GuildApplication.WriteTo order) or was withdrawn (KMS 0x2e,
    /// GMS2 46: the i64 request id). The character and account ids are 0 and the job fields equal, so both orders hold.</summary>
    internal string GuildRequestBytes(bool arrived, long id, string name, int level)
    {
        bool gms2 = game.Profile.IsGms2;
        var b = new List<byte>();
        Op(b, game.Profile.Number(Ms2.Net.Inbound.Guild));
        b.Add((byte)(arrived ? (gms2 ? 45 : 0x2d) : (gms2 ? 46 : 0x2e)));
        I32(b, (int)id); I32(b, (int)(id >> 32));
        if (arrived)
        {
            long guild = Guilds.Info?.Id ?? 0, now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            I32(b, (int)guild); I32(b, (int)(guild >> 32));
            I32(b, 0); I32(b, 0); I32(b, 0); I32(b, 0);     // the character and account ids
            Unicode(b, name); Unicode(b, "");
            I32(b, 1); I32(b, 1); I32(b, level);           // the job and job code, the level
            I32(b, 0); I32(b, 0); I32(b, 0);               // the trophy counts
            I32(b, (int)now); I32(b, (int)(now >> 32));
        }
        return Hex(b);
    }

    /// <summary>The live run's raw Insignia for the own pc (OnNametag: i32 object, u16 symbol, u8 shown).</summary>
    internal string OwnInsigniaBytes(ushort symbol, bool shown)
    {
        var b = new List<byte>();
        Op(b, game.Profile.Number(Ms2.Net.Inbound.Insignia)); I32(b, Me.ObjectId);
        b.Add((byte)symbol); b.Add((byte)(symbol >> 8)); b.Add(shown ? (byte)1 : (byte)0);
        return Hex(b);
    }

    internal string OwnUserStateBytes(int state)
    {
        ushort op = game.Profile.Number(Ms2.Net.Inbound.UserState);
        int id = Me.ObjectId;
        return $"{op & 0xff:X2} {op >> 8:X2} {id & 0xff:X2} {(id >> 8) & 0xff:X2} {(id >> 16) & 0xff:X2} {(id >> 24) & 0xff:X2} {state & 0xff:X2}";
    }

    /// <summary>The live run's raw OnBuff for the own pc, as <see cref="OwnUserStateBytes"/>: mode 0 adds effect
    /// <paramref name="id"/> at <paramref name="level"/> under <paramref name="key"/> for <paramref name="ms"/> from now
    /// (the owner header, then the state: start and end tick, id, level, overlap 1, enabled; a shield of 0), mode 1 removes
    /// the key (the header only). With <paramref name="owner"/>, the buff sits on that object (an npc), the own pc its caster.</summary>
    /// <summary>The last OnBuff packet of the own pc (for the live run's report).</summary>
    internal BuffPacket LastOwnBuff;

    internal string OwnBuffBytes(byte mode, int key, uint id, ushort level, uint ms, int owner = 0)
    {
        if (owner == 0) owner = Me.ObjectId;
        var b = new List<byte>();
        void I32(uint v) { b.Add((byte)v); b.Add((byte)(v >> 8)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 24)); }
        ushort op = game.Profile.Number(Ms2.Net.Inbound.Buff);
        b.Add((byte)op); b.Add((byte)(op >> 8)); b.Add(mode);
        I32(unchecked((uint)owner)); I32(unchecked((uint)key)); I32(unchecked((uint)Me.ObjectId));
        if (mode == 0)
        {
            uint now = unchecked((uint)game.Session.ServerTick);
            I32(now); I32(now + ms); I32(id); b.Add((byte)level); b.Add((byte)(level >> 8)); I32(1); b.Add(1);
            I32(0); I32(0);
        }
        return string.Join(" ", b.Select(x => x.ToString("X2")));
    }

    /// <summary>The live run's raw notice (inbound 0x71, <see cref="Ms2.Net.Packets.NoticeMessage"/>): kind 4 with
    /// <paramref name="flags"/>, the common string <paramref name="stringId"/> as the client numbers it, then the u16 for
    /// flags 0x10 or the i32 for 0x200, as the server fork writes them.</summary>
    internal string NoticeBytes(ushort flags, int stringId, int value)
    {
        var b = new List<byte>();
        void I32(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 24)); }
        ushort op = game.Profile.Number(Ms2.Net.Inbound.Notice);
        b.Add((byte)op); b.Add((byte)(op >> 8)); b.Add(4); b.Add((byte)flags); b.Add((byte)(flags >> 8));
        b.Add(1); I32(1); I32(stringId); I32(0);
        if ((flags & 0x10) != 0) { b.Add((byte)value); b.Add((byte)(value >> 8)); }
        else if ((flags & 0x200) != 0) I32(value);
        return string.Join(" ", b.Select(x => x.ToString("X2")));
    }

    void EnterOwnStateExit(int st)
    {
        if (ownStunEntry) return;   // the stun buff's entry of the running StateStun (TickOwnStateExit)
        bool fresh = ownStateExit.State != st;
        bool atOnce = ownStateExit.Enter(st, Me.ObjectId);
        if (fresh && ownStateExit.State == st) OwnStateEnterPlayed = ownStateExit.Played;
        ServerStatesEntered++;
        ServerStateExitLeft = atOnce ? 0 : ownStateExit.State == st ? ownStateExit.Left : -1;
        if (fresh && ownStateExit.State == st)
            if (LiveCheck) GD.Print($"live: server state 0x{st:x} runs its own exit: {ownStateExit.Cause}{(ownStateExit.Sequence != null ? " " + ownStateExit.Sequence : "")}, {(ownStateExit.Left < 0 ? "none comes" : $"{ownStateExit.Left:0.###} s")}{(ownStateExit.Played != null ? ", plays " + ownStateExit.Played : "")}{(ownStateExit.Hidden ? ", hidden" : "")}");
        int fallback = ownStateExit.TakeFallback();
        bool dash = ownStateExit.TakeDashEffect();
        if (player != null && IsInstanceValid(player)) player.SwimEffectsServerState(st);   // the body's state's vfunc_5
        if (atOnce && Me.LeaveServerState(st) && LiveCheck) GD.Print($"live: server state 0x{st:x} left at once (no state data){(fallback != 0 ? $" to its fallback 0x{fallback:x}" : "")}");
        if (dash) StartSwimDashEffect();   // after the fallback's enter, inside StateSwimDash::vfunc_4
        PlayOwnStateFace();
        SyncOwnStateCast();
    }

    /// <summary>The casting bar of <see cref="ownStateExit"/>'s casting-bar states: the left state's vfunc_5 stops the bar
    /// (FUN_1418e1390), then the entered state's vfunc_4 starts its cast (StartCastingText, or StartCasting with the param's
    /// defaults for StateAutoInteraction), whose OnCastingFinished sets the state's m_n48.</summary>
    void SyncOwnStateCast()
    {
        if (ownStateExit.TakeBarStopped()) CastingBar?.Cancel();
        if (ownStateExit.TakeCast() is not { } c) return;
        ownStateCasts++;
        LastOwnStateCast = c;
        if (CastingBar == null) { GD.Print("live: server state cast with no casting bar"); return; }
        string text = c.StringCommonId == Ms2.Ui.OwnStateExit.NoCaption ? "" : Ms2.Ui.Hud.MessageBoxData.Common(c.StringCommonId);
        if (c.StringCommonId == Ms2.Ui.OwnStateExit.NoCaption)
            CastingBar.StartCasting(ownStateCastListener, new Ms2.Ui.Hud.CastingParam { Duration = c.DurationMs });
        else
            CastingBar.StartCastingText(ownStateCastListener, text, c.DurationMs, showTime: false, activeBar: true, endText: "");
        if (LiveCheck) GD.Print($"live: server state 0x{ownStateExit.State:x} casts {c.DurationMs} ms \"{text}\"");
    }

    /// <summary>The live run's count of the casts the server-set states started, and the last one.</summary>
    internal int ownStateCasts;
    internal Ms2.Ui.OwnStateExit.CastRequest LastOwnStateCast;
    /// <summary>The HUD's casting bar runs a cast (UICastingBar::IsCasting).</summary>
    internal bool CastingBarRuns => CastingBar?.IsCasting == true;

    /// <summary>The server-set casting-bar state as the bar's ICastingEventListener: its finish sets m_n48; a replacing cast
    /// calls the base's empty OnCastingCancelled (none of the four overrides it).</summary>
    sealed class OwnStateCastListener : Ms2.Ui.Hud.ICastingEventListener
    {
        readonly Ms2.Ui.OwnStateExit exit;
        public OwnStateCastListener(Ms2.Ui.OwnStateExit exit) { this.exit = exit; }
        public void OnCastingFinished() => exit.CastFinished();
        public void OnCastingCancelled() { }
    }
    OwnStateCastListener ownStateCastListenerField;
    OwnStateCastListener ownStateCastListener => ownStateCastListenerField ??= new OwnStateCastListener(ownStateExit);

    bool ownStunEntry;
    /// <summary>The own buffs' stun this frame (AdditionalBuffList.StunEntry for the pc); the HUD sets it with the buff list.</summary>
    public Func<(int Stun, int Sub, string Animation)?> OwnBuffStun = () => null;
    /// <summary>The own PC's AdditionalCliList (the HUD holds it); null without the HUD.</summary>
    public Ms2.Ui.Skills.AdditionalBuffList OwnBuffList;

    /// <summary>The own PC's body as its buff list's alpha pass sets it (the list's Body).</summary>
    public Ms2.Ui.Skills.IBuffBody OwnBuffBody => ownBuffBody ??= new OwnBody(this);
    /// <summary>The own PC's tails (PC::m_mapTail1280), made with the first; they go with the field's PC (~PC).</summary>
    PcTails ownTails;
    /// <summary>The own PC's costume manager (PC::m_costumeManager, costumemanager.cpp:46): layer-4 buff costume sets.</summary>
    readonly Ms2.Ui.Skills.CostumeManager ownCostume = new();
    /// <summary>The field went: the next field's PC makes the held effects' tails again.</summary>
    bool ownTailsAgain;
    /// <summary>The own PC's tails (for the checks); null before the first.</summary>
    internal PcTails OwnTails => ownTails;
    Ms2.Ui.Skills.IBuffBody ownBuffBody;

    sealed class OwnBody : Ms2.Ui.Skills.IBuffBody
    {
        readonly LiveSession s;
        public OwnBody(LiveSession s) => this.s = s;
        Player P => s.player != null && IsInstanceValid(s.player) ? s.player : null;
        public bool IsPc => true;
        public bool IsLocalPlayer => true;
        public bool IsDead => P is { } p && (p.DeadFlag || p.State == Player.MoveState.Dead);
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) => FieldShadows.SetShadowEnabled(P, on);
        public void SetHideReason3(bool on) => P?.SetHideReason(RemoteLayer.BuffHideReason, on);
        // GameObject::vfunc_42 / PC::vfunc_42 (gameobject.cpp:885, pc.cpp:4546): the PC's own node and its equipment; the ridee is
        // its own object and keeps its alpha
        public void SetAlpha(float alpha)
        {
            NodeFade.Set(P?.Visual, alpha, true);
            s.OwnPartsAlpha(alpha);   // PC::vfunc_42's tail loop and random target (pc.cpp:4564-4570)
        }
        public void SetListHidden(bool hidden) { if (P is { } p) p.BuffHidden = hidden; }
        public void ApplyCostumeSet(uint costumeSetId)
        {
            var tables = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
            int gender = s.Me?.User?.Gender ?? 0;
            if (s.ownCostume.Apply(costumeSetId, gender, tables.CostumeSets, id => tables.Items.Get(id) != null))
                s.RedressOwn();
        }
        public void RemoveCostumeSet(uint costumeSetId)
        {
            if (s.ownCostume.Remove(costumeSetId)) s.RedressOwn();
        }
        public void ClearCostumeSet()
        {
            if (s.ownCostume.Clear()) s.RedressOwn();
        }
        public void AddTail(uint additionalId, int tailId, int overlapCount)
        {
            if (s.ownTails == null)
            {
                // AdditionalCliList::Add (additionalcli_2.cpp:205-206): if the buff arrives before the field's layer
                // and local player bind, keep it pending and attach on bind (AddHeldTails).
                if (s.remote == null || P is not { } p) { s.ownTailsAgain = true; return; }
                s.ownTails = s.remote.NewTails();
                s.ownTails.Set.SetVisible(p.Visual?.Visible ?? true);   // the bind's BodyShownSet keeps it (OwnBodyShown)
            }
            s.ownTails.Set.Add(additionalId, tailId, overlapCount);
        }
        public void SetTailCount(uint additionalId, int overlapCount) => s.ownTails?.Set.SetCount(additionalId, overlapCount);
        public void RemoveTail(uint additionalId) => s.ownTails?.Set.Remove(additionalId);
        public void ClearTails()   // ~PC (pc.cpp:785-789)
        {
            s.ownTails?.Set.Clear();
            s.ownTails = null;
            s.ownTailsAgain = false;
        }
        public bool IsBattleRiding => P?.Mount?.Data.Type == Ms2.Ui.RideOff.TypeBattle;   // PCBase::IsBattleRiding (pcbase.cpp:3182-3187)
        public void SetScale(float multiplier, float dt)
        {
            if (P is not { Visual: { } v } p) return;
            p.BuffScaleA8 = multiplier;
            if (p.BuffRatio == multiplier) return;
            p.BuffRatio = Ms2.Ui.Skills.BuffScale.Ease(p.BuffRatio, multiplier, dt);
            v.Scale = Vector3.One * p.BuffRatio;
        }
    }
    /// <summary>The live run's count of the stun buff's entries of StateStun.</summary>
    internal int BuffStunsEntered;
    /// <summary>The live run's count of frames the stun buff's vfunc_59(0x12) went to the own ridee, which does not take it.</summary>
    internal int BuffStunsToRidee;

    /// <summary>
    /// The frame of <see cref="ownStateExit"/> in PCBase::vfunc_53's order (<see cref="Ms2.Net.Replay.ActorFrame"/>, which
    /// PC::vfunc_53 calls, pc.cpp:4436): the running state's frame first (<see cref="OwnStateFrame"/>), whose exit enters
    /// StateIdle (the body's state from then) and whose StateStun reads the stun the list kept at its last update; then the
    /// list's stun steps (<see cref="OwnBuffUpdate"/>); then what the state plays on the body (the sequence, StateSpawn's hide,
    /// StateStun's pause and StateTransform's effect).
    /// </summary>
    void TickOwnStateExit(double delta)
    {
        var frame = new OwnFrame(this, delta);
        Ms2.Net.Replay.ActorFrame.Run(ref frame);
        SyncOwnStateCast();
        if (player == null || !IsInstanceValid(player)) return;
        player.SetStateSequence(ownStateExit.Played, ownStateExit.PlayedIsAction, ownStateExit.Plays);
        player.SetSpawnHidden(ownStateExit.Hidden);
        player.SetAnimationPaused(ownStateExit.Paused);
        if (ownStateExit.TakeEffect() is { } fx) PlayOwnEffect(fx);
        SyncOwnTalkEffect();
        EndTalkOfOwnState();
    }

    /// <summary>The own pc's part of <see cref="Ms2.Net.Replay.ActorFrame"/>: <see cref="OwnStateFrame"/>, then
    /// <see cref="OwnBuffUpdate"/>.</summary>
    readonly struct OwnFrame : Ms2.Net.Replay.IActorFrame
    {
        readonly LiveSession s;
        readonly double dt;
        public OwnFrame(LiveSession s, double dt) { this.s = s; this.dt = dt; }
        public void StateFrame() => s.OwnStateFrame(dt);
        public void BuffUpdate() => s.OwnBuffUpdate();
    }

    /// <summary>The running state's frame (CStateManager::Update): StateStun's reads the list's stun (FUN_1409709b0) as the
    /// last <see cref="OwnBuffUpdate"/> left it.</summary>
    void OwnStateFrame(double delta)
    {
        bool stunned = OwnBuffList?.IsStunned ?? false;   // FUN_1409709b0
        int st = ownStateExit.State;
        if (st == 0) return;
        if (ownStateExit.Advance(delta, Me.State, stunned) && Me.LeaveServerState(st))
        {
            if (LiveCheck) GD.Print($"live: server state 0x{st:x} left by its own exit");
            // the own exit enters StateIdle (vfunc_59(1), StateStun's at statestun.cpp:137-170), whose vfunc_4 rests the face
            // (stateidle.cpp:190): the looping "Stun" face ends with the stun; the body may have stood idle all along
            if (player != null && IsInstanceValid(player)) player.RestFace();
        }
        else if (ownStateExit.State == 0 && Me.State != st && LiveCheck) GD.Print($"live: server state 0x{st:x} replaced by state {Me.State}");
    }

    /// <summary>
    /// The own list's AdditionalCliList::Update stun steps (additionalcli_2.cpp:450-452): a changed list sums again, which
    /// clears its stun; then FUN_1409713b0 (:786-833), which enters StateStun each frame while an enabled effect stuns the
    /// living pc that is not in StateGrabTarget nor held by a riding pc with event buff 2 (<see cref="OwnStunMayEnter"/>),
    /// keeping the stun as the list's (<see cref="Ms2.Ui.Skills.AdditionalBuffList.IsStunned"/>), which the next state frame
    /// and the own magics read.
    /// </summary>
    void OwnBuffUpdate()
    {
        HelperBuffUpdate();   // the own mount's and guide's lists, updated as actors of their own (LiveSession.HelperBuffs)
        var list = OwnBuffList;
        list?.SumIfDirty();
        list?.UpdateBody((float)GetProcessDeltaTime());   // FUN_140972770 (additionalcli_2.cpp:453): the body alpha, hide reason 3 and the name tag
        if (ownTailsAgain && remote != null && player != null && IsInstanceValid(player)) { ownTailsAgain = false; list?.AddHeldTails(); ApplyOwnTail(); }
        if (ownTails != null && player != null && IsInstanceValid(player)) ownTails.Tick(player.Visual, SelfObjectId, player.DeadFlag || player.State == Player.MoveState.Dead);   // PC::Update's tail loop (pc.cpp:4478-4484)
        if (player == null || !IsInstanceValid(player) || Me.DeathOnlyStates || OwnBuffStun() is not { } s || !OwnStunMayEnter()) return;
        list?.LatchStun(s.Stun);   // :829
        // :831 vfunc_59(0x12): riding, it goes to the ridee, which has no StateStun (pcbase.cpp:1107-1110,
        // ridee.cpp:365-374), so the rider stays in StateRide and the mount in its state
        if (player.RideeRefuses(0x12))
        {
            if (BuffStunsToRidee++ == 0 && LiveCheck) GD.Print($"live: stun buff {s.Stun} while riding: the ridee keeps state 0x{player.RideeStateIds.State:x}");
            return;
        }
        if (!ownStateExit.EnterBuffStun(s.Stun, s.Sub, s.Animation)) return;
        BuffStunsEntered++;
        if (LiveCheck) GD.Print($"live: stun buff {s.Stun} enters StateStun, sub 0x{s.Sub:x}, plays {ownStateExit.Played}");
        ownStunEntry = true;
        try { Me.EnterOwnState(0x12); }
        finally { ownStunEntry = false; }
        player.EnterServerState(Ms2.Ui.BodyEntry.Idle);
        PlayOwnStateFace();
    }

    bool ServerStateHoldsBody() => ownStateExit.HoldsBody && Me.State == ownStateExit.State;
    /// <summary>A state the server put the own pc into runs: it replaced the body's StateIdle or StateSwim.</summary>
    bool ServerStateRuns() => ownStateExit.Runs(Me.State);

    /// <summary>The body's own Idle, Land and Fall while a state runs here: its frame moves by gravity only (StateStun::vfunc_3,
    /// statestun.cpp:126), so standing, falling and landing stay in it; another body state replaces it.</summary>
    void BodyStateEntered(int id)
    {
        if (ownStateExit.State != 0 && Me.State == ownStateExit.State && id is 1 or 4 or 5) return;
        Me.LeaveForBodyState(id);
    }

    double? OwnSequenceSeconds(string name) => player != null && IsInstanceValid(player) ? player.SequenceSeconds(name) : null;
    /// <summary>CGroupChatManager's chats from the group chat packets (0x8B); live only. The HUD sets its texts and its browser.</summary>
    public Ms2.Ui.GroupChatBook GroupChats => groupChats ??= new Ms2.Ui.GroupChatBook
    {
        Send = SendGroupChat,
        RefuseInvite = () => GameOptions.AccountCommunity.DisableGroupRequest,   // groupchatmanager.cpp:634
    };
    Ms2.Ui.GroupChatBook groupChats;
    /// <summary>The party window is loaded and open (FUN_141924630), for OnPartyMemberJoin's add-or-open; set by the HUD.</summary>
    public Func<bool> PartyWindowOpen = () => false;
    /// <summary>The game server session (its time sync), null before the field enter.</summary>
    public ClientSession GameSession => game?.Session;
    /// <summary>The packet loss meter of the game connection (null while there is none); see <see cref="Ms2.Net.TcpLossMonitor"/>.</summary>
    public Ms2.Net.TcpLossMonitor GameLoss => game?.Loss;
    /// <summary>CMainSystem::GetServerTime (mainsystem.cpp:390): game or login session server clock, else UTC now.</summary>
    public long ServerTime => (game?.Session ?? login?.Session)?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>The entered character's id (DAT_143ab2828), 0 before the field enter.</summary>
    public long CharacterId => entry?.Enter?.CharacterId ?? 0;
    /// <summary>The field the server sent the character to (RequestFieldEnter), null before the field enter.</summary>
    public int? FieldId => entry?.Field?.MapId;
    /// <summary>True once the current field entry has been answered with ResponseFieldEnter (after LoadUgcMap has populated CubeMap).</summary>
    public bool FieldEntryAnswered => fieldEntry.Answered;
    /// <summary>FUN_140930b40 (unit_14092f420_accountsessionstate.cpp:784-791): the field the server sent the character to is a dungeon
    /// (its field type, DAT_143ab2878, is 2 or its instance type, DAT_143ab287c, is 8; OnRequestFieldEnter keeps both,
    /// scenestategame.cpp:2341-2342). The dungeon room window's enter buttons are shut there. A refused entry keeps the field.</summary>
    public bool InDungeonField => entry?.Field is { SessionBlocksDungeon: true };
    /// <summary>DAT_143ab2878 == 2: the field type that disables the dungeon finder's party search button (uidungeoncategory.cpp:526).</summary>
    public bool PartySearchBlocked => entry?.Field is { PartySearchBlocked: true };
    /// <summary>The item inventory from the ItemInventory packets (OnItemInventory); live only.</summary>
    public readonly ItemBook Items = new();
    /// <summary>The bank (CStore, DAT_143ab2d80): the StorageInventory packets (0x22) applied as CStore::Dispatch does.</summary>
    public readonly StorageBook Storage = new();
    /// <summary>The bank sends (RequestItemStorage 0x18).</summary>
    public void SendStorage(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>The item lock (CItemLockManager): the ItemLock packets (0xDB) and the RequestItemLock sends (0x87).</summary>
    public readonly ItemLockBook LockBook = new();
    /// <summary>CItemBreakManager: the dismantle list and its sends; the HUD wires its delegates when the dialog opens.</summary>
    public readonly Ms2.Ui.Items.ItemBreakManager BreakManager = new();
    public void SendLock(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>The item enchant dialog's model (UIItemEnchantDialog): the ItemEnchant packets (0x97) and the RequestItemEnchant sends (0x5E).
    /// Find (the UI item of a uid) is set by the scene that opens the dialog.</summary>
    public readonly Ms2.Ui.Items.ItemEnchantBook EnchantBook = new();
    public void SendEnchant(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>The enchant scroll window's model (UIEnchantScrollDialog 0x4ee0): the EnchantScroll packets and sends. The
    /// client's dialog object always exists, so every packet is applied whether the window is open or not.</summary>
    public readonly Ms2.Ui.Items.EnchantScrollBook ScrollBook = new();
    /// <summary>The inventory dialog model over Items; a UI binds it. Only its Sort sends RequestItemInventory (the sort request, 0x14199c230); a tab switch sends nothing.</summary>
    public InventoryView Inventory { get; private set; }
    /// <summary>The field properties 0xCA sets (FieldProperties); a new field clears them.</summary>
    public readonly Ms2.Ui.Hud.FieldProperties FieldProperties = new();
    public readonly GlobalFactor Factors = new();   // CGloabalFactor: exp/meso rates of OnGlobalFactor
    /// <summary>CDynamicBanWordManager: the server's own ban words, for the chat lines it sends.</summary>
    public readonly Ms2.Ui.Hud.DynamicBanWords BanWords = new();
    /// <summary>CKeyTable's server side: the key bindings and quick slot pages (current page included) of OnKeyTable; live only.</summary>
    public readonly ServerKeyTable KeyTable = new();
    /// <summary>Raised after a KeyTable packet was applied (its mode: 0 load, 7 pages).</summary>
    public event Action<int> KeyTableChanged;
    /// <summary>OnItemLookChanged's dialog step (ugcmanager_4.cpp:3665-3667): the look mode and the own bag item with its new look.</summary>
    public event Action<byte, EquipItem> UgcItemLookApplied;
    /// <summary>OnBlueprintLookChanged's dialog step (ugcmanager_4.cpp:3691-3693): the own bag item with its new look.</summary>
    public event Action<EquipItem> UgcBlueprintLookApplied;
    /// <summary>Raised for the daily reset packet (RecvOp 0x10B, no body), after the quest refresh count went back to 0.</summary>
    public event Action DailyReset;
    /// <summary>Raised after a Mentoring packet (0x10A) went through the book, with its mode.</summary>
    public event Action<int> MentoringReceived;
    /// <summary>Outbound KeyTable (0x3A) mode 1: bind a single key (CKeyTable::SendKeyTableMode1, keytable.cpp:378).</summary>
    public void SendKeyTableBind(KeyBinding binding)
    {
        if (game == null) return;
        GD.Print($"live: key table send mode 1 key {binding.Key} code {binding.Code} priority {binding.Priority}");
        Send(new KeyTableBindRequest(binding));
    }
    /// <summary>Outbound KeyTable (0x3A) mode 2: save all key bindings (CKeyTable::SendKeysToServer, keytable.cpp:399).</summary>
    public void SendKeyTableSaveAll(IReadOnlyList<KeyBinding> bindings)
    {
        if (game == null) return;
        GD.Print($"live: key table send mode 2 ({bindings.Count} bindings)");
        Send(new KeyTableSaveAllRequest(bindings));
    }
    /// <summary>Outbound KeyTable (0x3A) mode 3: set a quick slot on a page (unit_14092f420_accountsessionstate.cpp:352).</summary>
    public void SendKeyTableSetQuickSlot(int page, int slot, QuickSlotEntry entry) { if (game != null) Send(new KeyTableSetQuickSlotRequest((short)page, entry.SkillId, entry.ItemId, entry.ItemUid, slot)); }
    /// <summary>Outbound KeyTable (0x3A) mode 4: add a quick slot on a page (unit_14092f420_accountsessionstate.cpp:418).</summary>
    public void SendKeyTableAddQuickSlot(int page, QuickSlotEntry entry) { if (game != null) Send(new KeyTableAddQuickSlotRequest(page, entry)); }
    /// <summary>Outbound KeyTable (0x3A) mode 5: remove a quick slot on a page (unit_14092f420_accountsessionstate.cpp:481).</summary>
    public void SendKeyTableRemoveQuickSlot(int page, int skillId, long itemUid) { if (game != null) Send(new KeyTableRemoveQuickSlotRequest((short)page, skillId, itemUid)); }
    /// <summary>Outbound KeyTable (0x3A) mode 8: set the active quick slot page (CKeyTable::SetQuickSlotPage, keytable.cpp:2547).</summary>
    public void SendKeyTableSetPage(int page) { if (game != null) Send(new KeyTableSetPageRequest(page)); }
    /// <summary>OnBadgeEquip mode 4: the error code (shown as a system notice, <see cref="Ms2.Ui.Hud.MyInfoController.GemEquipErrorKey"/>).</summary>
    public event Action<short> GemEquipError;
    /// <summary>OnBadgeEquip modes 0 and 1, for any PC of the field (the own one included): a gem put on or taken off.</summary>
    public event Action<BadgeEquipMessage> BadgeEquipped;
    /// <summary>A PC's battle stance changed (OnUserBattle, scenestategame.cpp:3269-3288, on a change: PC::vfunc_66), the own one
    /// included: the object id and the new emotion (m_unk_160; nonzero is the stance).</summary>
    public event Action<int, int> BattleStanceChanged;
    /// <summary>A damage record took HP from the own PC (MyPC::vfunc_112, mypc.cpp:4913-4918).</summary>
    public event Action OwnDamaged;
    /// <summary>The HUD's target HP bar (UIUpperHpBar 0x4e3d); the field's npcs and players feed it on add, remove, HP and
    /// damage records. Null without a HUD.</summary>
    public Ms2.Ui.Hud.UpperHpBarController TargetBar;
    /// <summary>The HUD's stance gauge (UIStanceBar 0x4f9a, Unk_AcFindUI(20378)); every buff list of the field feeds it for an
    /// effect the own PC cast. Null without a HUD or without the movie.</summary>
    public Ms2.Ui.Skills.IStanceBar StanceBar;
    /// <summary>The HUD's kill counter (UIKillCount 0x4e51); the own PC's hit records feed it. Null without a HUD.</summary>
    public Ms2.Ui.Hud.KillCountController KillCount;
    /// <summary>The HUD's npc duel bar (UINpcDuelHPBarDialog 0x4f62); the npcs' buff lists feed its effect clip. Null without
    /// a HUD.</summary>
    public Ms2.Ui.Skills.IDuelBuffPanel DuelBar;
    int selfEmotion;
    /// <summary>A PC's battle stance (PCBase::vfunc_65): the own one's or a shown remote one's.</summary>
    public bool InBattle(int objectId) => objectId == selfObject ? SelfInBattle : remote?.InBattle(objectId) ?? false;
    /// <summary>OnTaxi, after its ids joined the found-taxi list (<see cref="StubHudData.FoundTaxis"/>).</summary>
    public event Action<Ms2.Net.Packets.TaxiFound> TaxiFound;
    /// <summary>OnNotice (0x71, scenestategame.cpp:9216): a system notice, routed by <see cref="Ms2.Ui.Hud.NoticeController"/>.</summary>
    public event Action<NoticeMessage> Notice;
    /// <summary>UIMessengerBrowser::vfunc_84 (0x1d, uimessenger.cpp:2829): a user's chat line, and the packet's reader for the
    /// <see cref="WeddingChatHall"/> after a type 0x19 line (the handler reads it only with feature 0x104).</summary>
    public event Action<ChatMessage, Func<WeddingChatHall>> UserChat;
    /// <summary>UIMessengerBrowser::vfunc_85 (0x1e, uimessenger.cpp:2963): the items the chat lines link, by uid.</summary>
    public event Action<ChatItemLinks> UserChatItemLink;
    /// <summary>MessengerBrowserStamp (0x12C): the chat types the chat windows' target lists hide.</summary>
    public event Action<MessengerBrowserStamp> MessengerBrowserStamped;
    /// <summary>The local player's skill book (JobSystem): the own FieldAddUser's block (OnAddUser, scenestategame.cpp:11135) and the
    /// Job packets (OnJob); null before one arrives.</summary>
    public SkillBook SkillBook { get; private set; }
    /// <summary>WorldService::OnObjectCreated for the MyPC (OnAddUser, scenestategame.cpp:11214): the own FieldAddUser, after its
    /// stats and skill book are in; the game scene's HUD dialogs that wait for a local player open from it
    /// (<see cref="Ms2.Ui.Hud.GameSceneHudOpen"/>).</summary>
    public event Action OwnPcCreated;
    /// <summary>The own PC picked an EP ball (scenestategame.cpp:2438-2446): its EP plus the ball's, and its max, for the own
    /// EP gauge's SetEp.</summary>
    public event Action<long, long> OwnEpBallPicked;
    /// <summary>CSceneStateGame::OnStat (@0x1417176b0, scenestategame.cpp:9440-9442) on every own Stat (0x2E) packet:
    /// calls MyPC::vfunc_74(hp, maxHp) unconditionally, even when HP itself did not change.</summary>
    public event Action<long, long> OwnStatReceived;
    /// <summary>The skill point state of OnSkillPoint (0x44, scenestategame.cpp:4241).</summary>
    public readonly Ms2.Ui.Skills.SkillPoints SkillPoints = new();
    /// <summary>A SkillBookTree (0x10C) packet, for the skill window's vfunc_79.</summary>
    public event Action<SkillBookTreePacket> SkillBookTree;
    /// <summary>After each 0x44 (UIStatusEventDispatcher event 0xf).</summary>
    public event Action SkillPointsChanged;
    /// <summary>RequestSkillBookTree mode 0 (UISkillBookTreeDialog::OnLoadComplete): a read request for the saved tabs.</summary>
    public void RequestSkillBookTree() => Send(new SkillBookTreeRequest());
    /// <summary>The character window's stat point requests (CStatPointManager::RequestAdd / RequestReset, FUN_140710590): as
    /// <see cref="SendSkillBook"/>, false when the packet went nowhere. Points are added with the packets the protocol has for them
    /// (<see cref="AttributePointAddRequest.For"/>).</summary>
    public bool SendAttributePoint(Ms2.Net.Wire.IOutPacket packet)
    {
        if (packet is not AttributePointAddRequest add || game is not { } g) return SendSkillBook(packet);
        foreach (var one in add.For(g.Profile))
            if (!SendSkillBook(one)) return false;
        return true;
    }
    /// <summary>The skill window's own requests (FUN_140710590): the tab save (RequestSkillBookTree mode 1) and Job.</summary>
    /// <summary>False when the packet went nowhere (no game connection, or the profile has no number for it): the window must not
    /// wait for an answer then.</summary>
    public bool SendSkillBook(Ms2.Net.Wire.IOutPacket packet)
    {
        var g = game;
        if (g == null) return false;
        if (!g.Profile.Has(packet.Op)) { GD.PushWarning($"live: send {packet.GetType().Name} failed: no {g.Profile.Name} number for {packet.Op}"); return false; }
        Send(packet);
        return true;
    }
    /// <summary>A SkillMacro (0xD1) mode 0 packet, the compact skill control window's vfunc_79 (@0x140f9fee0).</summary>
    public event Action<SkillMacroPacket> SkillMacro;
    /// <summary>CSceneStateGame::OnCheckCharNameResult (scenestategame.cpp:4698): the name change check's answer.</summary>
    public event Action<CheckCharNameResult> CharNameChecked;
    /// <summary>OnUgc modes 0 (<see cref="UgcUploadError"/>), 2 (<see cref="UgcUploadAccepted"/>) and 4 (<see cref="UgcUploadPath"/>):
    /// the game server's answers to an upload it takes first.</summary>
    public event Action<UgcMessage> UgcUploadAnswer;
    /// <summary>ResponseCube mode 0x3f (<see cref="ResponseCubeBlueprintUpload"/>): new blueprint item created for upload
    /// (CUgcManager::FUN_14188ff10, ugcmanager_4.cpp:3931).</summary>
    public event Action<ResponseCubeBlueprintUpload> BlueprintUploadCreated;
    /// <summary>UIMessageBox::HandleChangeCharNameButton's send (uimessagebox.cpp:2109): SendOp CheckCharName.</summary>
    public void CheckCharName(string name, long itemUid) => Send(new CheckCharNameRequest(name, itemUid));
    /// <summary>The compact tabs of the last SkillMacro mode 2 (CSkillSystem::FUN_141767ae0 @0x141767ae0, m_lstCompact), or of
    /// the window's SetCompactConfigs; empty before either.</summary>
    public IReadOnlyList<SkillMacroTab> CompactConfigs { get; set; } = Array.Empty<SkillMacroTab>();
    /// <summary>SendOp::SkillMacro mode 0 (UISkillCompactControlDialog::OnLoadComplete @0x140fa06a0): a read request.</summary>
    public void RequestSkillMacro() { if (game != null) Send(new SkillMacroRequest()); }
    /// <summary>SendOp::SkillMacro mode 1 (SendSkillMacroMode1 @0x140fa1240, the window's close): every tab.</summary>
    public void SaveSkillMacro(IReadOnlyList<SkillMacroTab> tabs) { if (game != null) Send(new SkillMacroSave(tabs)); }
    /// <summary>Raised after the local player's skill book changed (the Job packet's mode).</summary>
    public event Action<int> SkillBookChanged;
    /// <summary>
    /// The local player's AdditionalCliList feed: the own FieldAddUser's list (DecodeListPacket, additionalcli_2.cpp:721, each
    /// one an add) and each OnBuff 0x47 (scenestategame.cpp:7591) whose owner is the local player. Null = the own actor was
    /// replaced (its list's dtor runs ClearAll, additionalcli_2.cpp:184). Kept until the HUD
    /// takes them (<see cref="TakeBuffs"/>), then raised.
    /// </summary>
    public event Action<BuffPacket> BuffReceived;
#if MS2_TESTHOOKS
    /// <summary>Harness: each 0x47 buff packet whose owner is another object (an npc's debuff from an own skill). The own
    /// mount's and the own guide's buffs are not raised here: they are the own side's helpers, each with its own list
    /// (<see cref="OwnRideeBuffs"/>, <see cref="OwnGuideBuffs"/>).</summary>
    public event Action<BuffPacket> OtherBuffReceived;
#endif
    /// <summary>g_upperTargetId: the ServerEnter object id (CSceneStateGame::OnServerEnter, scenestategame.cpp:2071), 0 before
    /// the entry.</summary>
    public int UpperTargetId => entry?.Enter?.ObjectId ?? 0;
    readonly Queue<BuffPacket> pendingBuffs = new();
    bool buffsTaken;
    /// <summary>The buff packets kept so far, and raise <see cref="BuffReceived"/> from now on.</summary>
    public BuffPacket[] TakeBuffs()
    {
        buffsTaken = true;
        var all = pendingBuffs.ToArray();
        pendingBuffs.Clear();
        return all;
    }
    void OwnBuff(BuffPacket b)
    {
        if (buffsTaken) BuffReceived?.Invoke(b);
        else pendingBuffs.Enqueue(b);
    }
    /// <summary>
    /// The Prestige packets (0x11C, CSceneStateGame::OnPrestige, scenestategame.cpp:8815), raised after the session's
    /// <see cref="Adventure"/> and the PC's level took them, for the HUD's part (status events, the dialog, the bar). A
    /// packet with no HUD to see it changes only the data, as the client's handler finds no dialog or bar then.
    /// </summary>
    public event Action<PrestigeMessage> PrestigeReceived;
    /// <summary>
    /// The Meso packet (0x39, CSceneStateGame::OnMeso, scenestategame.cpp:7006), raised after <see cref="Me"/> took the new
    /// balance: the change (new - old) and the packet's kind, for FUN_1413612c0's chat line (:7019). The balance itself
    /// reaches the HUD through <see cref="MyCharacter.Changed"/> (status event 8, :7020).
    /// </summary>
    public event Action<long, int> MesoChanged;
    /// <summary>The Meret packet (0x3A, OnMeret :7025) after <see cref="Me"/>'s balances were left to the HUD: the wallet and delta.</summary>
    public event Action<MeretUpdate> MeretReceived;
    /// <summary>The global client's merat balance and its change (<see cref="NexonCashMessage"/> kind 0).</summary>
    public event Action<long, long> CashBalanceReceived;
    /// <summary>The MeretUse packet (0x117, OnMeretUse :7053): the red balance and its delta.</summary>
    public event Action<MeretUseUpdate> MeretUseReceived;
    /// <summary>The CurrencyToken packet (0x3B, OnCurrencyToken :7094).</summary>
    public event Action<CurrencyTokenUpdate> CurrencyTokenReceived;
    /// <summary>PlaySystemSound (0xC3, :4389): the sound key.</summary>
    public event Action<SystemSound> SystemSoundReceived;
    /// <summary>SmartPush (0xD7, :7335).</summary>
    public event Action<SmartPushMessage> SmartPushReceived;
    /// <summary>GlobalPortal (0xC1, OnGlobalPortal :4369): UIGlobalPortalDialog::OnGlobalPortalPacket.</summary>
    public event Action<GlobalPortalPacket> GlobalPortalReceived;
    /// <summary>RecallScroll (0xBC, OnRecallScroll :8038): UIRecallScrollNotifyDialog's open and close.</summary>
    public event Action<RecallScrollPacket> RecallScrollReceived;
    /// <summary>UISystemMailNotifyDialog (0x4edc): the C++ object lives for the whole run (CUIService keeps it), so the session keeps
    /// the controller and the HUD makes its movie.</summary>
    public readonly Ms2.Ui.Hud.SystemMailNotifyDialogController SystemMailNotify = new();
    /// <summary>The UserConditionEvent packet, after the dialog took it.</summary>
    public event Action<UserConditionEventPacket> UserConditionEventReceived;
    /// <summary>NoticeDialog (0xCF, UINoticeDialog::OnNoticeDialog).</summary>
    public event Action<NoticeDialogMessage> NoticeDialogReceived;
    /// <summary>NewsNotification (0x9F, :3789).</summary>
    public event Action<NewsNotification> NewsNotificationReceived;
    /// <summary>WebOpen (0x9B, scenestategame.cpp:3743).</summary>
    public event Action<WebOpenMessage> WebOpenReceived;
    /// <summary>OnItemDropNotice: a drop notice for the chat log.</summary>
    public event Action<ItemDropNotice> ItemDropNoticed;
    /// <summary>AppendMessageKillBoss (UIMessengerBrowser::FUN_141a22ee0): the boss kill line for the chat log.</summary>
    public event Action<BossKillNotice> BossKillNoticed;
    /// <summary>AppendMessageAssistBonus (UIMessengerBrowser::FUN_141a22fc0): the field boss assist line for the chat log.</summary>
    public event Action<BossAssistNotice> BossAssistNoticed;
    /// <summary>ItemUse mode 4 named a dialog to open (the item function's notifyDlg, e.g. "TimeRunEventDialog"); the HUD
    /// opens it by type name (Unk_GaGetUIByName&lt;UIDialog&gt;(notifyDlg)->FUN_141924680, scenestategame.cpp:8629-8630).</summary>
    public event Action<string> ItemNotifyDialog;

    /// <summary>CSceneStateGame::OnItemUse mode 4 (scenestategame.cpp:8627): the item's function notifyDlg names a dialog to open; else its notifyMsg
    /// shows a box: string 0x5f6 with the item's name, a line break, the common string of the key.</summary>
    void ItemUseNotify(int itemId)
    {
        var data = ItemDataOf(itemId);
        if (data == null) return;
        string dlg = data.NotifyDlg, msg = data.NotifyMsg;
        if (dlg.Length != 0) { ItemNotifyDialog?.Invoke(dlg); return; }
        if (msg.Length == 0) return;
        string name = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ItemName(itemId);
        string text = Ms2.Quest.ClientFormat.Format(Ms2.Ui.Hud.MessageBoxData.Common(0x5f6), name) + "\n" + (Ms2.Ui.Hud.MessageBoxData.CommonByKey(msg) ?? "");
        Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(text, 0, null, "");
    }

    /// <summary>OnMyInfo's result 0 for the local player: the motto set, for the open character window's setTodayMemo.</summary>
    public event Action<string> OwnMottoChanged;

    /// <summary>
    /// CSceneStateGame::OnMyInfo (scenestategame.cpp:4195, <see cref="MyInfoNotice"/>): the player of the object id, or nothing.
    /// The own player: result 0 sets the motto and the character window's setTodayMemo (FindDialog(0x2711)->vfunc_99); else
    /// the message in a box, or common string 0x8b9 of the motto when the message is empty. Another player: its motto.
    /// </summary>
    void OnMyInfo(MyInfoNotice n)
    {
        if (!n.Own)
        {
            bool found = remote?.SetMotto(n.ObjectId, n.Motto) ?? false;
            if (LiveCheck) GD.Print($"live: my info object {n.ObjectId} motto \"{n.Motto}\"{(found ? "" : " (not here)")}");
            return;
        }
        if (Me.User == null) return;
        if (n.Result == 0)
        {
            Me.SetMotto(n.Motto);
            OwnMottoChanged?.Invoke(n.Motto);
        }
        else
        {
            string text = n.Message.Length == 0
                ? Ms2.Quest.ClientFormat.Format(Ms2.Ui.Hud.MessageBoxData.Common(MyInfoNotice.RefusedId), n.Motto)
                : n.Message;
            Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(text, 0, null, "");
        }
        if (LiveCheck) GD.Print($"live: my info own result {n.Result} motto \"{n.Motto}\" message \"{n.Message}\"");
    }

    /// <summary>The Job packet's mode 3 (scenestategame.cpp:7537-7565, <see cref="Ms2.Ui.JobErrorNotice"/>): error 18's box, then
    /// the notice. The client shows it for any PC FindPCById finds; the server sends it with the requester's own object, so
    /// only that one is taken here.</summary>
    void ShowJobError(int error, int value)
    {
        var (notice, box) = Ms2.Ui.JobErrorNotice.Text(error, value, Ms2.Ui.Hud.MessageBoxData.Common);
        if (box != null) Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(box, 0, null, "");
        if (notice.Length != 0) SystemNoticeSink?.Invoke(notice);
        if (LiveCheck) GD.Print($"live: job error {error} notice \"{notice}\"{(box != null ? " with a box" : "")}");
    }

    /// <summary>The changeJobs effects played on the own PC (the scripted run counts them).</summary>
    public int JobChangeEffects { get; private set; }

    /// <summary>Raised after ItemUse mode 6 sent the Beauty request.</summary>
    public event Action<BeautyReq> BeautyRequested;
    /// <summary>OnItemUpdate (scenestategame.cpp:3214) for the local player's worn item: the item event dispatcher's vfunc_23 (the item's id), whose listeners (the item colour dialog, vfunc_24 @0x1419adf80) take it.</summary>
    public event Action<int> OwnItemUpdated;
    /// <summary>The own player's skin colour changed (OnUserSkinColor, scenestategame.cpp:3252-3257: the item event hub's slot 0, which the beauty shop listens to).</summary>
    public event Action OwnSkinColor;
    /// <summary>CSceneStateGame::OnItemBox (@0x141739e40): the box result; the consumer checks the item's function (OpenItemBox / SelectItemBox) as the client does.</summary>
    public event Action<ItemBoxResult> ItemBoxResulted;
    /// <summary>Inbound 0x31 body: UIBeautyShopDialog::OnBeautyShopPacket (uibeautyshopdialog.cpp:1510) or UIBeautyShopStyleDialog's
    /// FUN_140f05a80 (uibeautyshopstyledialog.cpp:1205) reads it, whichever is open (<see cref="Ms2.Ui.Hud.BeautyPacketRouter"/>).</summary>
    public event Action<byte[]> BeautyPacketReceived;
    /// <summary>The wire profile of the game session (KMS until one is connected); the beauty readers differ by profile.</summary>
    public ProtocolProfile GameProfile => game?.Profile ?? ProtocolProfile.Kms2525;
    /// <summary>The game connection is to a server of the extended dialect; false on any other server and with no game connection. Between
    /// two servers (<see cref="Migrating"/>) it is the left one's answer, so a menu made again in that time keeps its entry.</summary>
    public bool ExtendedServer => game is { } g ? g.Profile.ExtendedValues : Migrating && leftExtendedServer;
    /// <summary>The adventure data the client keeps in globals (DAT_143ab2958..3318): session-lived, so a field change keeps
    /// the exp, the filled level, the claimed levels and the missions.</summary>
    public readonly Ms2.Ui.AdventureData Adventure = new();
    /// <summary>The global inventory's auto-equip (feature 232): its pending item, queue, excluded items and switch live as long
    /// as the session, as the client's inventory; the HUD sets what it reads of the field. Reset by the server enter
    /// (Unk_Inventory::Clear) and the own FieldAddUser.</summary>
    public readonly Ms2.Ui.Hud.AutoEquip AutoEquip = new();
    /// <summary>The auto-equip's put-on of its pending item (OnItemPutOn, scenestategame.cpp:3125-3138): the item id, for the
    /// HUD's s_msg_item_auto_install_equipment notice and the bind box close.</summary>
    public event Action<int> AutoEquipPutOn;
    bool? autoEquipFeature;
    /// <summary>Feature 232 (0xe8, the auto-equip), as UiModel.IsFeatureEnabled reads it.</summary>
    bool AutoEquipFeature()
    {
        if (autoEquipFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.Hud.AutoEquip.FeatureId - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        autoEquipFeature = on;
        return on;
    }
    /// <summary>The worn lapenshards (MyPC's table, filled by OnLapenshard), session-lived like the PC.</summary>
    public readonly Ms2.Ui.LapenshardData Lapenshards = new();
    /// <summary>Inbound 0x11B, every mode the client reads (the worn table is already updated).</summary>
    public event Action<LapenshardMessage> LapenshardReceived;
    bool? fishingFeature;
    /// <summary>Feature 0xb (the fishing book's packets), read like <see cref="MissionFeature"/>.</summary>
    bool FishingFeature()
    {
        if (fishingFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabled(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.Feature.Fishing - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        fishingFeature = on;
        return on;
    }
    /// <summary>The own look's items: the gear, then the outfit layer while its period shows it (WornEquips.Look with
    /// OutfitShown, the rule RemoteLayer's LookOf reads for the other players; the own PC is built by the same
    /// CSceneStateGame::OnAddUser, scenestategame.cpp:11135-11248). Null before the own equips are in.</summary>
    public IReadOnlyList<EquipItem> OwnLook()
    {
        var equips = Me?.Equips;
        if (equips == null) return null;
        var outfit = WornEquips.OutfitShown(CodiFeature(), Me.CodiStart, Me.CodiEnd, ServerTime) ? Me.Outfit2 : null;
        var hidden = Me.HiddenSlots;
        var gemHidden = ownGemHidden;
        bool hasHidden = hidden is { Count: > 0 }, hasGem = gemHidden.Count > 0;
        var result = new List<EquipItem>(equips.Count + (outfit?.Count ?? 0));
        for (int i = 0; i < equips.Count; i++)
            if ((!hasHidden || !hidden.Contains(equips[i].Slot)) && (!hasGem || !gemHidden.Contains(equips[i].Slot))) result.Add(equips[i]);
        if (outfit != null)
            for (int i = 0; i < outfit.Count; i++)
                if ((!hasHidden || !hidden.Contains(outfit[i].Slot)) && (!hasGem || !gemHidden.Contains(outfit[i].Slot))) result.Add(outfit[i]);
        return result;
    }

    /// <summary>The own worn items a Customize tag hides (Customize::Equipment::HideSlot), the ones <see cref="OwnLook"/> leaves
    /// out: gear, then the outfit while its period shows it. Null while no slot is hidden.</summary>
    List<EquipItem> OwnTagged()
    {
        var hidden = Me?.HiddenSlots;
        if (hidden is not { Count: > 0 } || Me.Equips is not { } equips) return null;
        var outfit = WornEquips.OutfitShown(CodiFeature(), Me.CodiStart, Me.CodiEnd, ServerTime) ? Me.Outfit2 : null;
        var result = new List<EquipItem>();
        foreach (var e in equips) if (hidden.Contains(e.Slot)) result.Add(e);
        if (outfit != null) foreach (var e in outfit) if (hidden.Contains(e.Slot)) result.Add(e);
        return result;
    }

    /// <summary>The own body's items: <see cref="OwnLook"/> with any active buff costume set on layer 4 and the craft's gear
    /// on layer 5 (the photo copies and the look of a character take <see cref="OwnLook"/>).</summary>
    IEnumerable<EquipItem> OwnWornWithGear() => Ms2.Ui.CraftGear.With(Ms2.Ui.Skills.CostumeManager.With(OwnLook(), ownCostume.Items), ownGear.Gear);

    /// <summary>A character on the field now: the own one (MyCharacter's user block and look) or another player's (the layer's record);
    /// null when it is not here. WorldService::FUN_141bd1530's answer, for the dungeon closing photo's copies.</summary>
    public CharacterLook LookOfCharacter(long characterId)
    {
        if (Me?.User is { } u && u.CharacterId == characterId && OwnLook() is { } worn)
            return new CharacterLook(characterId, u.Name ?? "", u.Gender, u.Job, worn, u.Skin);
        return remote?.LookOfCharacter(characterId);
    }

    /// <summary>The enchant dialog's re-read item put back where it is held: a worn equip into the worn lists (the client's
    /// in-place body read, UIItemEnchantDialog::UpdateItemFromPacket) and its glow brought to the new level on the kept models
    /// (RestoreItem, uiitemenchantdialog.cpp:1175-1182: SetItem + FUN_1411dd280, no model rebuilt; a failure, an armor piece
    /// or a level in the same glow grade changes nothing on the body); a bag item as an inventory update.</summary>
    void StoreEnchantedItem(EquipItem item)
    {
        if (Me.ReplaceWornItem(item))
        {
            OwnLookChanged?.Invoke();   // the portrait PC's item update listener (PortraitPC::vfunc_24, portraitpc.cpp:287-291)
            if (player != null && GodotObject.IsInstanceValid(player)
                && Look.PlayerLook.RefreshWorn(player, OwnWornWithGear(), OwnHeld(), OwnTagged()) > 0)
            {
                OwnBuffList?.ApplyAlphaBlending();
                OwnVisualRedressed?.Invoke();
            }
        }
        else Items.Apply(new ItemMessage.Update(item.Uid, item));
    }

    /// <summary>Raised after the own player's 3D meshes are redressed (equip, costume, craft gear, held tool), so active
    /// outline copies on the player silhouette rebuild.</summary>
    public Action OwnVisualRedressed;

    /// <summary>The own body follows a change of its worn items (<see cref="Look.PlayerLook.Redress"/>): MyPC::vfunc_127 /
    /// vfunc_128 (mypc.cpp:4892-4915) for a put-on or put-off, the worn item's model update for an ItemUpdate read again, and
    /// the held item on layer 5 (FUN_14165f1f0's vfunc_127 / vfunc_128, pc.cpp:3434-3460) when one is held or let go.</summary>
    void RedressOwn(EquipSlot? force = null)
    {
        OwnLookChanged?.Invoke();
        RedressBody(force);
    }

    /// <summary>A drag or slider gave a worn item another shape: the body only, no portrait mark (no item event goes out in the
    /// client; the portrait is copied when the page is left, <see cref="OwnEditPageLeft"/>).</summary>
    void ReshapeOwn()
    {
        OwnLookReshaped?.Invoke();
        RedressBody(null, reshaped: true);
    }

    void RedressBody(EquipSlot? force, bool reshaped = false)
    {
        if (player == null || !GodotObject.IsInstanceValid(player)) return;
        Look.PlayerLook.Redress(player, OwnWornWithGear(), force, OwnHeld(), OwnTagged(), reshaped);
        OwnBuffList?.ApplyAlphaBlending();   // PC::vfunc_127 / vfunc_128's FUN_141656710 (pc.cpp:1410, :1425): the new models take the buff alpha
        OwnVisualRedressed?.Invoke();
    }

    /// <summary>The own body's items changed (a put-on, put-off, worn item update, outfit, costume, gear, held item, tag or gem
    /// transparency change, an enchant re-read): the portrait PC's item event listeners mark it for a copy
    /// (<see cref="Ui.PortraitView.MarkDirty"/>).</summary>
    public event Action OwnLookChanged;

    /// <summary>A worn item of the own body has another shape (<see cref="MyCharacter.ReshapeWorn"/>).</summary>
    public event Action OwnLookReshaped;

    /// <summary>The beauty, dye or item edit page is left: the portrait PC copies the own PC again, changed or not (vfunc_149 of the
    /// PC at WorldService::FUN_141bd3620, uibeautyshopdialog.cpp:1797-1799, uiitemcoloringdialog.cpp:672-674,
    /// uiitemeditdialog.cpp:473-475).</summary>
    public void OwnEditPageLeft() => OwnLookChanged?.Invoke();

    /// <summary>The own PC's shown items (CEquipment::CollectShownItems, equipment.cpp:850, all six layers): the body's items
    /// and the item held on layer 5. Items null before the own equips are in.</summary>
    public (IEnumerable<EquipItem> items, EquipItem held) OwnShown() => OwnLook() == null ? default : (OwnWornWithGear(), OwnHeld());

    /// <summary>The item worn on layer 5: the instrument or fishing state's held item while active (StatePlayInstrument::vfunc_4
    /// / StateFishing::EquipRod's vfunc_127), else the held object's weapon, which comes back at the state's end.</summary>
    EquipItem OwnHeld() => player?.InstrumentModels.Held ?? player?.FishingModels.Held ?? HeldItem.WornEquip(WornLayer);

    void RedressOwnFromPreview() => RedressOwn();

    /// <summary>PC::FUN_1416591e0 / FUN_141656780 (pc.cpp:1836-1905): re-tints the live own player's 3D skin meshes.</summary>
    public void PreviewOwnSkinColor(SkinColor skin)
    {
        if (player != null && GodotObject.IsInstanceValid(player)) Look.PlayerLook.SetSkinColor(player, skin);
    }

    bool? codiFeature;
    /// <summary>Feature 0x8e (the outfit tab's period, FUN_1411df7d0), as UiModel.IsFeatureEnabled reads it.</summary>
    bool CodiFeature()
    {
        if (codiFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[0x8e - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        codiFeature = on;
        return on;
    }
    bool? missionFeature;
    /// <summary>Feature 0xfb (the adventure missions), as UiModel.IsFeatureEnabled reads it.</summary>
    bool MissionFeature()
    {
        if (missionFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabled(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.Hud.AdventureLevelTable.MissionFeature - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        missionFeature = on;
        return on;
    }
    /// <summary>CCharacterAbilityManager (a singleton): the learned abilities, the last reset and the extra points, from the
    /// CharacterAbility packets (0xDF); session-lived, so the login load and a field change keep them.</summary>
    public readonly Ms2.Ui.CharacterAbilityData CharacterAbility = new();
    /// <summary>CCharacterAbilityTable, which mode 2 checks the id against (FUN_140f29cc0); set by the HUD that reads it.
    /// Before a HUD set it (only the login load comes then) an id is taken as it comes.</summary>
    public Ms2.Ui.Hud.CharacterAbilityTable CharacterAbilityTable;
    /// <summary>A CharacterAbility packet that changed <see cref="CharacterAbility"/> (mode 0, or mode 2 of a known id),
    /// for the dialog and the game menu (OnCharacterAbility tells them only then).</summary>
    public event Action<CharacterAbilityMessage> CharacterAbilityReceived;
    /// <summary>The fishing book's catch records (the Fishing packets, 0xC4, modes 7 and 8; scenestategame.cpp, FUN_140cd9840);
    /// session-lived, so a field change keeps them.</summary>
    public readonly Ms2.Ui.FishingBookData FishingBook = new();
    /// <summary>The fields with extra drops of an extended server (0xE004), for the field rewards window; gone with the game connection.</summary>
    public readonly Ms2.Ui.Hud.FieldRewardBook FieldRewards = new();
    /// <summary>The breakable objects' and liftable cubes' server states (RecvOp Breakable 0x4F, Liftable 0x73).</summary>
    public readonly Ms2.Ui.BreakableObjects Breakables = new();
    public readonly Ms2.Ui.LiftableObjects Liftables = new();
    /// <summary>The field's liftable target boxes (WorldService m_540).</summary>
    public readonly Ms2.Ui.LiftableTargetBoxes LiftTargets = new();
    /// <summary>The field's vibrate objects and their running vibrators (WorldService m_5e8 and m_468; RecvOp Vibrate 0x75,
    /// HideVibrate 0x76, ShowVibrate 0x77).</summary>
    public readonly Ms2.Ui.FieldVibrates Vibrates = new();
    /// <summary>The own pc's cube mode and craft (PC::m_nCubeModeFFC, m_pCubeCraft).</summary>
    public readonly Ms2.Ui.CubeCraftState CubeCraft = new() { UiHidden = static () => Ms2Godot.Ui.MovieLayerHost.Layers.HudHidden };
    CubeCraftOwner cubeCraftOwner;
    /// <summary>A Fishing packet that changed <see cref="FishingBook"/>, for the open fishing book (it fills its tab again).</summary>
    public event Action<FishingMessage> FishingReceived;
    public CharacterCreateRefused LastRefusal { get; private set; }
    /// <summary>The own mastery exp, grade rewards received and gathering counts (OnMastery, UserEnv modes 8/9);
    /// session-lived, the exp read from the user block on the first use.</summary>
    public readonly Ms2.Ui.MasteryData Mastery = new();
    /// <summary>CMasteryTable, which the grade of an exp value comes from; set by the HUD that reads it.</summary>
    public Ms2.Ui.Items.MasteryRecipeTable MasteryTable;
    /// <summary>A Mastery packet (0xCD) after it was applied to <see cref="Mastery"/>; mode 0 carries the gain, the old
    /// grade and whether the grade changed.</summary>
    public event Action<MasteryMessage, uint, int, bool> MasteryReceived;
    /// <summary>A hit on the own player (OnSkillDamage 0x3D): the damage record's total (negative when the player is the
    /// victim), one per target record (MyPC::vfunc_113 posts NotifyDamagedMyPC of each, mypc.cpp:1265).</summary>
    public event Action<long> SelfDamaged;

    /// <summary>Monotonic client clock time (seconds) when the own player last took damage, dealt damage, or held boss
    /// aggro; negative before any combat event on this field.</summary>
    public double LastCombatTime { get; private set; } = -1;

    /// <summary>True while the own player took damage, dealt damage, or held boss aggro within the Photo Mode combat cooldown.</summary>
    public bool InCombatCooldown => Ms2.Ui.Hud.PhotoModeState.IsInCombatCooldown(Godot.Time.GetTicksMsec() / 1000.0, LastCombatTime);

    /// <summary>Records a combat event on the monotonic clock for client-side Photo Mode combat gating.</summary>
    public void MarkCombatNow() => LastCombatTime = Godot.Time.GetTicksMsec() / 1000.0;

    internal void NoteBossAggro(int ownerActor)
    {
        if (ownerActor != 0 && ownerActor == selfObject) MarkCombatNow();
    }
    /// <summary>A damage number the field's skill damage records show (RemoteLayer, UIDamageText's show test passed): the
    /// number and the npc it is on (null when the target is not an npc).</summary>
    public event Action<Ms2.Ui.Hud.DamageNumber, FieldNpcs.Placed, Ui.DamageTarget> DamageNumbered;
    /// <summary>OnExpUp's number for the own PC (scenestategame.cpp:4152): mode 0, a gain, no npc of the packet's npc id
    /// (an npc of the id keeps the gain: <see cref="NpcExpShown"/>); the gain and its exp type.</summary>
    public event Action<long, int> ExpGained;

    /// <summary>OnExpUp mode 0 (scenestategame.cpp:4180): the packet and whether the rest exp was above 0 before it, for the
    /// exp chat lines (FUN_1413606c0).</summary>
    public event Action<ExpUp, bool> ExpLogged;

    /// <summary>OnLevelUp of the own PC (scenestategame.cpp:9545-9567): the old level and the packet's, raised for each own
    /// LevelUp packet (a rise or not) before NotifyChangeMyLevel.</summary>
    public event Action<int, int> OwnLevelChanged;
    /// <summary>The own job changed by a Job packet of mode 0, 2 or 7: NotifyStatusChanged(4) (scenestategame.cpp:7463/7485/7506), also without a skill book.</summary>
    public event Action OwnJobChanged;

    /// <summary>OnPrestige kind 2 of the own PC (scenestategame.cpp:8851-8862): the old adventure level and the packet's.</summary>
    public event Action<int, int> OwnAdventureLevelChanged;

    /// <summary>DAT_143ab2900, OnAdventurerBar's count (scenestategame.cpp:4082).</summary>
    public int AdventurerBarCount { get; private set; }
    /// <summary>OnAdventurerBar: the game menu's FUN_141939620 follows.</summary>
    public event Action AdventurerBarChanged;
    /// <summary>DAT_143ab2943, AdventureProtect's account state byte (KMS 0x131, scenestategame.cpp:5371; 7 = verified).</summary>
    public byte AccountState { get; private set; }

    /// <summary>The commonResource.xml keys of CommonResource +0x328 and +0x5b0 (commonresource.h).</summary>
    public const string LevelUpEffectKey = "EFFECT_LEVEL_UP", AdventureLevelUpEffectKey = "EFFECT_ADVENTURE_LEVEL_UP", JobChangeEffectKey = "changeJobs";

    /// <summary>
    /// The effect query of OnLevelUp (scenestategame.cpp:9520-9540) and OnPrestige kind 2 (:8838-8849): a CommonResource
    /// effect whose actor is the PC's ridee while it rides, else the PC, with the PC's object kind (1 own, 3 another).
    /// </summary>
    void PlayPcEffect(int objectId, bool own, string key)
    {
        string path = CommonEffectPath(key);
        if (string.IsNullOrEmpty(path)) return;
        if (!own)
        {
            bool played = remote?.PlayActorEffect(objectId, path) ?? false;
            if (LiveCheck) GD.Print($"live: effect {key} on object {objectId}: {(played ? "played" : "no actor")}");
            return;
        }
        if (player == null || !IsInstanceValid(player)) return;
        var actor = player.Mount?.Visual ?? player.Visual;
        if (actor == null) return;
        if (LiveCheck) GD.Print($"live: effect {key} on the own {(player.Mount?.Visual != null ? "ride" : "PC")}: {path}");
        OwnEffectsPlayed?.Invoke(path);
        ReleaseKeptEffect(SpawnKeptEffect(path, actor, Ms2.Audio.SoundMusicEffectState.CasterMyPc));
    }
    /// <summary>The CommonResource value of an effect key (commonResource.xml); null when it cannot be read.</summary>
    string CommonEffectPath(string key)
    {
        try { return Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(key); }
        catch (Exception ex) { GD.PushWarning($"common effect {key}: {ex.Message}"); return null; }
    }

    /// <summary>An npc's exp gain shown when its death sequence ended (<see cref="NpcLayer.ExpShown"/>): the npc and the exp.</summary>
    public event Action<FieldNpcs.Placed, long> NpcExpShown;
    /// <summary>A live npc made (FieldAddNpc) and removed (FieldRemoveNpc, its object id), the quest navigator's notifies.</summary>
    public event Action<FieldNpcs.Placed> NpcAdded;
    public event Action<int> NpcRemoved;
    /// <summary>An npc left the field: its cut scene balloons go with it (NotifyRemoveGameObject, worldservice_1.cpp:3214).</summary>
    void OnNpcRemoved(int id) { Cinematic.RemoveGameObject(id); NpcRemoved?.Invoke(id); }
    /// <summary>The live field's npcs, dead or not; none before the field is entered.</summary>
    public IEnumerable<FieldNpcs.Placed> LiveNpcs => remote?.Npcs ?? Enumerable.Empty<FieldNpcs.Placed>();
    /// <summary>The live npc of the object id is dead (CNpc IsDead); false when there is none.</summary>
    public bool NpcDead(int objectId) => remote?.NpcDead(objectId) ?? false;
    /// <summary>The field's PCs' HUD entity state (state 0x3f, hidden, buff list, dead), set by the field layer on each
    /// change; the chat balloon, profile image and name tag parts take it.</summary>
    public readonly Ms2.Ui.Hud.PcHudFeed PcHud = new();

    /// <summary>Another PC of the field is dead (<see cref="RemoteLayer.PcDead"/>).</summary>
    public bool PcDead(int objectId) => remote?.PcDead(objectId) ?? false;
    public (int NpcId, long Hp, long MaxHp)? NpcHp(int objectId) => remote?.NpcHp(objectId);
    /// <summary>The npc's buff list's effects (AdditionalCliList::FUN_1409725f0), null for none.</summary>
    public IEnumerable<Ms2.Ui.Skills.AdditionalBuff> NpcBuffsOf(int objectId) => remote?.NpcBuffsOf(objectId);
    /// <summary>The AdditionalCliList of an object id (the own player's, another player's or an npc's); null for none.</summary>
    public Ms2.Ui.Skills.AdditionalBuffList BuffsOf(int objectId) => remote?.BuffsOf(objectId);
    /// <summary>A drop reached a player who picked it (CDropItem::SetState(3), dropitem.cpp:671-695): the player (null for the
    /// own PC), then the meso, or the count and icon path of a type 3 item; nothing for another picker or item.</summary>
    public event Action<Ui.DamageTarget, long> MesoGained;
    public event Action<Ui.DamageTarget, int, string> ItemGained;
    /// <summary>A FieldAddItem read, and whether the field made a drop of it (InitDrop's tests: the owner, the item data, the model).</summary>
    public event Action<FieldAddItem, bool> DropAdded;
    /// <summary>A notice of the drop layer's pickup request (0x43 the bag is full, 0x45 the drop is out of reach).</summary>
    public event Action<int> DropNotice;
    /// <summary>A system sound of the drop layer's pickup request (the key, and whether a sound played).</summary>
    public event Action<string, bool> DropSystemSound;
    /// <summary>Auto loot asked for a drop (its object id).</summary>
    public event Action<int> DropAutoRequest;
    /// <summary>The own pet asked for a drop (the drop's and the pet's object ids).</summary>
    public event Action<int, int> DropPetRequest;
    /// <summary>The server refused a pickup: the drop's object id and the answer's mode.</summary>
    public event Action<int, int> DropRefused;
    /// <summary>The field's drop of the object id: where it is, its state and its effects (<see cref="DropLayer.Shown"/>).</summary>
    public (Vector3 At, int State, bool Glow, bool BeEffect)? DropShown(int objectId) => drops?.Shown(objectId);
#if MS2_TESTHOOKS
    public int[] DropIds() => drops?.DropIds() ?? [];
    public (int Item, bool Requested, float Distance, float Range)? DropProbe(int objectId) => drops?.Probe(objectId);
#endif
    /// <summary>The constants of the field's drop of the object id, and whether they are the SP and EP orbs' (<see cref="DropLayer.SetOf"/>).</summary>
    public (Ms2.Formats.World.DropConstants Set, bool SpepBall)? DropSet(int objectId) => drops?.SetOf(objectId);
    /// <summary>An OnFieldPickupItem read for a drop of the field (picked or refused).</summary>
    public event Action<FieldPickupItem> DropPickupRead;
    /// <summary>The region skill objects' ids of the field (OnRegionSkill 0x4C modes 0 and 1): mode 5's damage needs one
    /// (OnRegionSkillDamage drops the packet when GetRegionSkillObject finds none).</summary>
    readonly Dictionary<int, (int Skill, short Level)> regionSkills = new();
    /// <summary>The field's OnRegionSkill messages in order, for a <see cref="World.RegionSkills"/> node made after them; cleared
    /// with the ids on a new field.</summary>
    public readonly List<Ms2.Net.Packets.RegionSkillMessage> RegionSkillLog = new();
    /// <summary>An OnRegionSkill message (0x4C modes 0-2) of the current field.</summary>
    public event Action<Ms2.Net.Packets.RegionSkillMessage> RegionSkillReceived;
    /// <summary>CMainSystem::GetServerTick (mainsystem.cpp:312); 0 without a session.</summary>
    public int ServerTick => game?.Session.ServerTick ?? 0;
    /// <summary>UserEnv mode 8 or 9 replaced the gathering counts or the received rewards.</summary>
    public event Action MasteryEnvChanged;
    /// <summary>UserEnv mode 0 (CSceneStateGame::OnUserEnv, scenestategame.cpp:4424-4433): a title was added to the own list;
    /// UIRewardNotify::FUN_141ac0ac0 shows its toast.</summary>
    public event Action<int> TitleAdded;

    /// <summary>The local player's record for the character window: the own FieldAddUser, Stat, AttributePoint, UserEnv,
    /// HomeCommand and own AddPlayer proxy; live only.</summary>
    public MyCharacter Me { get; private set; } = new();
    /// <summary>The own pc's move-speed rates (PCBase::vfunc_96, pcbase.cpp:2269-2274), fed by the own stat rows (the own
    /// FieldAddUser's block and each own stat packet); the bound player moves by them.</summary>
    public readonly Ms2.Net.Replay.OwnMoveSpeed OwnMoveSpeed = new();
    /// <summary>CAchieveManager: the local player's trophies and their tally from the Achieve packets (0x5E); live only.
    /// The trophy data (Xml achieve/*.xml) is read on a pool thread from the game server entry (<see cref="TrophyData"/>).</summary>
    public Ms2.Ui.AchieveBook Achieves => achieves ??= AchieveBook();
    Ms2.Ui.AchieveBook achieves;
    /// <summary>DAT_143ab30e0: the UserEnv mode 3 collection grades by id (the trophy rows' reqCondition marks).</summary>
    public IReadOnlyDictionary<uint, byte> CollectionGrades { get; private set; } = new Dictionary<uint, byte>();
    /// <summary>UserEnv mode 3 (OnUserEnv, scenestategame.cpp:4441-4458): the grades were replaced; the trophy dialog redraws
    /// (FUN_1418a8f80).</summary>
    public event Action CollectionChanged;
    /// <summary>The fame points per alliance and the fame log (UserEnv modes 0xa-0xd, DAT_143ab3220 / DAT_143ab31e8);
    /// session-lived.</summary>
    public readonly Ms2.Ui.FameBook Fame = new();
    /// <summary>A UserEnv fame mode after it was applied to <see cref="Fame"/>; mode 0xd (LogEntry) gives the
    /// s_fame_point_update chat line (scenestategame.cpp:4520).</summary>
    public event Action<Ms2.Ui.FameBook.Change> FameChanged;
    /// <summary>A Quest packet after it was applied to <see cref="Quests"/>, with whether the quest of a Complete, Update, Abandon or
    /// Expired was known before (modes 3, 4, 6 and 7 return early without it, questmanager_2.cpp:990-1090).</summary>
    public event Action<QuestMessage, bool> QuestReceived;
    /// <summary>The trophy dialog's sends (Achieve 0x46, RequestUserEnv 0x69).</summary>
    public void SendAchieve(Ms2.Net.Wire.IOutPacket packet) => Send(packet);
    /// <summary>GetTally()->Sum(); 0 before an Achieve packet (the data is not read for it).</summary>
    public uint AchieveSum => achieves?.Sum ?? 0;
    /// <summary>Raised when OnPacket refreshes the character window (UIMyInfoDialog::FUN_141a5a560).</summary>
    public event Action AchievesChanged;

    /// <summary>CUserMail (g_143ab2ee0): the player's mails from the Mail packets (0x54, CSceneStateGame::OnMail); live
    /// only. Until the HUD sets its texts the book resolves with an empty set (no system mail template).</summary>
    public Ms2.Ui.MailBook Mails => mails ??= new Ms2.Ui.MailBook(Ms2.Ui.MailTexts.Empty()) { CharacterId = () => CharacterId, ShownName = Ms2Godot.Ui.StreamerView.ShownName };
    Ms2.Ui.MailBook mails;
    /// <summary>CBlackMarketMan (blackmarketman.cpp): the own listings and the search results from the BlackMarket packets
    /// (0x98, OnBlackMarket @0x140a20650); live only. Its sends (BlackMarket 0x5F) go out while the game connection is up.
    /// The HUD sets the texts, the item data and the dialog.</summary>
    public Ms2.Ui.BlackMarketBook BlackMarket => blackMarket ??= new Ms2.Ui.BlackMarketBook
    {
        Send = SendBlackMarket, ActionBlocked = a => Blocks.FindBlockedAction(a) != null,
        FeeDiscountRate = () => GameRuleSales.BlackMarketFeeDiscountRate,
        FeeDiscountBegin = () => GameRuleSales.BlackMarketFeeDiscountBegin, FeeDiscountEnd = () => GameRuleSales.BlackMarketFeeDiscountEnd,
    };
    Ms2.Ui.BlackMarketBook blackMarket;
    /// <summary>The black market sends (BlackMarket 0x5F).</summary>
    public void SendBlackMarket(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>CMesoMarketMan (mesomarketproductcli.cpp:181-585): the meso market's limits, counts, own listings and search
    /// result from the MesoMarket packets (0x99, OnMesoMarket @0x140d6e490); live only. Its sends (MesoMarket 0x81) go out
    /// while the game connection is up. The HUD sets the texts and the mesos.</summary>
    public Ms2.Ui.MesoMarketBook MesoMarket => mesoMarket ??= NewMesoMarket();

    Ms2.Ui.MesoMarketBook NewMesoMarket()
    {
        var b = new Ms2.Ui.MesoMarketBook { Send = SendMesoMarket, ActionBlocked = a => Blocks.FindBlockedAction(a) != null };
        b.BlockNotice += a => Blocks.Blocked(a);    // ShowBlockNotice(block, kind, 0)
        return b;
    }
    Ms2.Ui.MesoMarketBook mesoMarket;
    /// <summary>The meso market sends (MesoMarket 0x81).</summary>
    public void SendMesoMarket(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>IsDialogClosed(0x4e49) == 0: the mail list is open (set by the HUD).</summary>
    public Func<bool> MailListOpen = () => false;

    /// <summary>OnAutoRevive (scenestategame.cpp:4332): the milliseconds until the automatic revive; the HUD opens
    /// UIAutoReviveCountDownDialog (0x4ea2) and arms it.</summary>
    public Action<int> AutoReviveStarted;
    /// <summary>The mail dialogs' sends (Mail 0x2D).</summary>
    public void SendMail(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>The revive dialog's sends (Revival 0x1F, RequestMoveField): fire and forget like the client's.</summary>
    public void SendRevival(Ms2.Net.Wire.IOutPacket packet) => Send(packet);
    /// <summary>The field breakables' tag pass sends (Breakable 0x27, WorldService::FUN_141bc3560).</summary>
    public void SendBreakable(Ms2.Net.Packets.BreakableRequest packet)
    {
        Send(packet);
        if (LiveCheck) GD.Print($"live: breakable request {packet}");
    }
    /// <summary>The vibrate objects' tag pass sends (Vibrate 0x26, WorldService::FUN_141bc3560).</summary>
    public void SendVibrate(Ms2.Net.Packets.VibrateRequest packet) => Send(packet);

    /// <summary>CBuddyManager: the friends, requests and blocks from the Buddy packets (0x61, CSceneStateGame::OnBuddy); live
    /// only. Its sends (Buddy 0x30) go out while the game connection is up.</summary>
    public Ms2.Ui.BuddyBook Buddies => buddies ??= new Ms2.Ui.BuddyBook
    {
        Send = SendBuddy,
        AutoReject = () => GameOptions.AccountCommunity.DisableBuddyRequest,     // buddymanager.cpp:186, :243
    };
    Ms2.Ui.BuddyBook buddies;
    /// <summary>CMentoringManager: the mentors, mentees, attendance and counts from the Mentoring packets (0xA6,
    /// mentoringmanager.cpp:255); live only. Its sends (Mentor 0xA1) go out while the game connection is up.</summary>
    public Ms2.Ui.MentoringBook Mentoring => mentoring ??= new Ms2.Ui.MentoringBook
    {
        Send = packet => { if (game != null) Send(packet); },
        Common = key => Ms2.Ui.Hud.MessageBoxData.CommonByKey(key) ?? "",
        ServerTime = () => ServerTime,
        FindPlayer = id => id == selfObject || (remote?.HasUserOrHeld(id) ?? false),
        SelfObject = () => selfObject,
    };
    Ms2.Ui.MentoringBook mentoring;
    /// <summary>CFieldMetaTable's guaranteed npc spawns (m_guarantee), filled by LegionBattle (OnLegionBattle,
    /// scenestategame.cpp:8480-8507); the world map and the game dictionary show a boss's next spawn time from it.</summary>
    public readonly Ms2.Ui.Hud.SpawnNpcGuarantees SpawnGuarantees = new();
    /// <summary>CClubClientManager: the clubs and club invites from the Club packets (0xF6, OnClub @0x140b158c0); live only, and
    /// only while feature 0x56 (Club) is on. Its sends (Club 0x95) go out while the game connection is up.</summary>
    public Ms2.Ui.ClubBook Clubs => clubs ??= new Ms2.Ui.ClubBook { Send = SendParty, FeatureEnabled = ClubFeature };
    Ms2.Ui.GameRankingClient gameRanking;
    bool? gameRankingFeature;
    /// <summary>CGameRankingCli (gamerankingcli.cpp): web ranking cache and POST /irrq.aspx client.</summary>
    public Ms2.Ui.GameRankingClient GameRanking => gameRanking ??= new Ms2.Ui.GameRankingClient
    {
        FeatureEnabled = id => id == Ms2.Ui.GameRankingClient.Feature && GameRankingFeature(),
        IsGms2 = () => GameProfile?.IsGms2 == true,
        ContentShutdown = () => this.ContentShutdown.IsShutdown(Ms2.Ui.Hud.GameRankingDialogController.ShutdownContent),   // content 0x32 (gamerankingcli.cpp:704)
        Now = () => GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ZoneOffset = () => Ms2.Net.MsTime.CalcZoneOffset,
        User = () => (Session.ServerId, accountId, CharacterId),
        GuildId = () => Guilds.GuildId,
        PostWeb = (body, done) => ProfileImageService.PostRanking(body, done),
        PrefetchProfile = (charId, key) => ProfileImageService.Images.Path(charId, key, true),
        PrefetchGuildMark = (guildId, key) => ProfileImageService.Marks.Path(guildId, key, ""),
    };
    bool GameRankingFeature()
    {
        if (gameRankingFeature is { } v) return v;
        bool on = false;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.GameRankingClient.Feature - 1]); }
        catch (Exception) { }
        gameRankingFeature = on;
        return on;
    }
    Ms2.Ui.ClubBook clubs;
    bool? clubFeature;
    bool ClubFeature()
    {
        if (clubFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.ClubBook.Feature - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        clubFeature = on;
        return on;
    }
    /// <summary>Test seam: the Club feature gate decided without the data set.</summary>
    internal void SetClubFeature(bool on) => clubFeature = on;
    /// <summary>CGuildManager: the guild id, this character's join requests and the search results from the Guild packets
    /// (0x8A); live only. Its sends (Guild 0x4B) go out while the game connection is up; its name over a player's head goes
    /// to that PC (<see cref="HeadGuildName"/>).</summary>
    public Ms2.Ui.GuildBook Guilds
    {
        get
        {
            if (guilds != null) return guilds;
            guilds = new Ms2.Ui.GuildBook
            {
                Send = SendGuild,
                RefuseInvite = () => GameOptions.AccountCommunity.DisableGuildRequest,   // m_refuseGuildInvite, flag 5
            };
            guilds.HeadGuildName += HeadGuildName;
            guilds.PreloadPlayer += PreloadPlayer;
            // the recall skill (guildmanager.cpp:773-782): FUN_1404d3400, then CanRecall with its box
            guilds.RecallMembers = () => RecallChecks.GuildMembersOutsideTutorial(guilds.Members, TutorialField);
            guilds.CanRecall = count =>
            {
                if (RecallChecks.CanRecall(RecallFactsNow(), count, out int notice)) return true;
                if (notice != 0) CommonBoxSink?.Invoke(notice);
                return false;
            };
            guilds.CommonBox = id => CommonBoxSink?.Invoke(id);
            guilds.GuildVsGameOpen = () => EventStates.GuildVsGameOpen;   // CGameRule::IsGuildVsGameOpen
            return guilds;
        }
    }
    Ms2.Ui.GuildBook guilds;

    /// <summary>COptimizer::AddPreloadPlayer (@optimizer.cpp:536) from the party and guild managers.</summary>
    void PreloadPlayer(long characterId)
    {
        if (remote != null && IsInstanceValid(remote)) remote.PlayerHide.AddPreloadPlayer(characterId);
    }

    /// <summary>
    /// PC::vfunc_129 for the guild packets' name over a head (0x4d / 0x4e by name, 0x22 the local player's): the own
    /// character's (<see cref="MyCharacter.ApplyHeadGuildName"/>; the HUD's own tag follows its Changed) or another player's
    /// here (<see cref="RemoteLayer.SetGuildName"/>); WorldService::FUN_141bd1420 searches both.
    /// </summary>
    void HeadGuildName(string name, string guildName)
    {
        bool own = Me.ApplyHeadGuildName(name, guildName);
        bool other = !own && remote != null && IsInstanceValid(remote) && remote.SetGuildName(name, guildName);
        if (LiveCheck) GD.Print($"live: head guild name '{guildName}' on {(own ? "own" : other ? "other" : "nobody here")}");
    }
    /// <summary>OnMinimapPing @0x14173de10 (scenestategame.cpp:6806-6815): the ping for the minimap dialog's AddPing (set by the HUD).</summary>
    public event Action<MinimapPingMessage> MinimapPinged;
    public event Action<MassiveEventMessage> MassiveEventReceived;
    /// <summary>WorldService's field timer (m_800-m_808), which the Trigger 0xf kinds set (triggerservice.cpp:527).</summary>
    public readonly Ms2.Ui.Hud.WorldTimer FieldTimer = new();
    /// <summary>Trigger 0xf kind 1 (triggerservice.cpp:531): the trigger timer dialog (0x4e95) opens or closes.</summary>
    public event Action<TriggerDialogCommand> TriggerTimerReceived;
    /// <summary>Trigger Ui sub 0xc (CTriggerService::OnTypingGame @0x141863030, triggerservice.cpp:769): the digit count and the time limit in ms.</summary>
    public event Action<int, int> TypingGameReceived;
    /// <summary>Trigger Dialog kinds 2 and 5 (triggerservice.cpp:556-600), after the field timer is set: the PvP observer
    /// dialog's (0x4e96) match, for the HUD.</summary>
    public event Action<TriggerDialogCommand> PvpObserverReceived;
    /// <summary>Trigger Dialog kind 4 (CTriggerService::FUN_141862110, triggerservice.cpp:620-629), after the field timer was set: a
    /// duration above 0 opens the trigger timer 0x4e95 and the team PvP score dialog 0x4ed3.</summary>
    public event Action<TriggerDialogCommand> PvpTeamTimerReceived;
    public event Action<RoomTimerMessage> RoomTimerReceived;
    /// <summary>Trigger 0x13 (OnSidePopupTalk, triggerservice.cpp:683): a side popup talk for UISidePopupTalk (0x4f57).</summary>
    public event Action<TriggerSidePopup> SidePopupReceived;
    /// <summary>The NpcNotice modes the HUD shows (0 the timed system line, 3 the side popup talk).</summary>
    public event Action<NpcNotice> NpcNoticeReceived;
    /// <summary>WorldShareInfo mode 0 (OnWorldShareInfo, scenestategame.cpp:9756): an announced npc for the HUD's boss notice.</summary>
    public event Action<Ms2.Net.Packets.SpecialNpcInfo> WorldShareInfoReceived;
    /// <summary>What the HUD's boss notice did with the last <see cref="WorldShareInfoReceived"/> (shown or the refusing check),
    /// for the live run's world share line.</summary>
    internal string WorldShareInfoNotice { get; set; }
    /// <summary>Worldmap (UIWorldMapDialog::vfunc_79, uiworldmapdialog.cpp:400-421): the boss icons and hot spot ranks the
    /// world map asked for.</summary>
    public event Action<Ms2.Net.Packets.Worldmap> WorldmapReceived;
    /// <summary>MoveEventField (UIWorldMapDialog::vfunc_79, uiworldmapdialog.cpp:413-420): the refusal of a world map portal move
    /// (mode 0 s_err_timeevent_move_field, 1 s_err_timeevent_same_continent), for the open world map.</summary>
    public event Action<byte> MoveEventFieldReceived;
    /// <summary>StoryBook (UICartoonDialog::OnBookPacket, uicameraeditdialog.cpp:724): the book id of the story book to show.</summary>
    public event Action<int> StoryBookReceived;
    public event Action<TriggerDuelHpBar> DuelHpBarReceived;      // Trigger type 0x15 (OnNpcDuelHpBar), the HUD's when it listens
    /// <summary>Trigger type 0xc (CTriggerService::OnTextPopup @0x141861fc0): cube trigger XML script for UITriggerEditorDialog.</summary>
    public event Action<string> TriggerScriptReceived;
    /// <summary>Trigger type 0x16 (CTriggerService::FUN_141862930 @0x141862930): trigger rollback result for UITriggerEditorDialog.</summary>
    public event Action<int> TriggerBoxResultReceived;
    /// <summary>Sends an outbound Trigger packet (LoadScript / SaveScript / DiscardScript) on the game connection.</summary>
    public void SendTrigger(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The current field's placed cube map, or null before the field builds.</summary>
    internal Ms2.Ui.CubeCellMap CurrentCubeCells => FieldCubeCells();
    /// <summary>The minimap dialog's ping send (MinimapPing 0xB1).</summary>
    public void SendMinimapPing(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>The guild dialog's sends (Guild 0x4B).</summary>
    public void SendGuild(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    /// <summary>The open friend dialogs' vfunc_79 on a Buddy packet, after the book took it (set by the HUD).</summary>
    public event Action<BuddyMessage> BuddyPacket;
    /// <summary>The friend dialogs' sends (Buddy 0x30, EventReward 0x97).</summary>
    public void SendBuddy(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game == null) return;
        Send(packet);
#if MS2_TESTHOOKS
        BuddySends++;
        if (CommunitySteps) LastBuddySent = packet.ToString();
#endif
    }
    /// <summary>CBuddyManager::SendBuddyMode20 (@0x140ae55a0, buddymanager.cpp:243): Buddy mode 20 with auto-reject flag.</summary>
    public void SendBuddyAutoReject(bool disableBuddyRequest) => SendBuddy(new BuddyAutoRejectRequest(disableBuddyRequest));
    /// <summary>MyPC::SendRequestRideMode6 (@0x14152dff0, mypc.cpp:3631): RequestRide mode 6 with disable-single-riding flag.</summary>
    public void SendRideOption(bool disableSingleRiding) { if (game != null) Send(new RideOptionRequest((byte)(disableSingleRiding ? 1 : 0))); }
    /// <summary>CTradeManagerEx (trademanagerex_1.cpp): the trade with another player from the Trade packets (0x82,
    /// OnTrade @0x14185bd20); live only. Its sends (Trade 0x49) go out while the game connection is up. The partner is
    /// looked up in the field's users (WorldService::FUN_141bd1530): the name and the picture key.</summary>
    public Ms2.Ui.TradeBook Trades => trades ??= new Ms2.Ui.TradeBook
    {
        Send = SendTrade, FindPlayer = TradePartner,
        BlockedMessage = () => Blocks.BlockedMessage(0x20), TradeBlocked = () => Blocks.Blocked(0x20),
        // CGameOption's community block +8 (Unk_CommunityStateB m_bDisableTradeRequest, trademanagerex_1.cpp:388)
        RefuseTrade = () => GameOptions.AccountCommunity.DisableTradeRequest,
    };
    Ms2.Ui.TradeBook trades;
    /// <summary>The trade sends (Trade 0x49).</summary>
    public void SendTrade(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }
    Ms2.Ui.TradePartner TradePartner(long characterId) =>
        FieldUsers().FirstOrDefault(u => u.CharacterId == characterId) is { } u ? new Ms2.Ui.TradePartner(u.Name ?? "", u.Picture ?? "") : null;
    /// <summary>The field's users for the friend dialog's nearby tab: the own one and the others the tracker holds
    /// (FieldAddUser); empty before the field is built.</summary>
    public IEnumerable<UserBlock> FieldUsers()
    {
        if (Me.User != null) yield return Me.User;
        if (remote == null) yield break;
        foreach (var a in remote.Tracker.Snapshot())
            if (a.Add?.User is { } u && u.CharacterId != CharacterId) yield return u;
    }

    /// <summary>The players of WorldService's proxy map (m_930), the own one too.</summary>
    readonly Ms2.Net.PlayerProxyMap playerProxies = new();

    /// <summary>The field was left, by an entry in the game or for another server: WorldService's proxies go with it. A refused
    /// entry leaves no field.</summary>
    void ForgetProxies()
    {
        playerProxies.Clear();
        petProxies.Clear();
        PlayerProxiesCleared?.Invoke();
    }

    void KeepPlayerProxy(ProxyGameObj p)
    {
        if (p.Command == 3)
        {
            playerProxies.Add(p);
            PlayerProxyAdded?.Invoke(p);                          // AddProxyObject (worldservice_1.cpp:5180)
        }
        else if (p.Command == 4)
        {
            if (playerProxies.Remove(p.ObjectId) is { } gone) PlayerProxyRemoved?.Invoke(gone.CharacterId);
        }
        else if (p.Command == 5 && playerProxies.Update(p) is { } held)
            PlayerProxyChanged?.Invoke(held, p.UpdateFlags);      // scenestategame.cpp:11390
    }

    /// <summary>A player's proxy came (ProxyGameObj command 3): the windows' vfunc_3 (UIEntityEventDispatcher,
    /// uientityeventlistener.cpp:146).</summary>
    public event Action<ProxyGameObj> PlayerProxyAdded;
    /// <summary>A player's proxy took an update (command 5) with these flags: the windows' vfunc_5 (:172).</summary>
    public event Action<ProxyGameObj, int> PlayerProxyChanged;
    /// <summary>All of them went with the field.</summary>
    public event Action PlayerProxiesCleared;
    /// <summary>The field's player proxies with their updates, the own one too.</summary>
    public IReadOnlyCollection<ProxyGameObj> PlayerProxies => playerProxies.All;
    /// <summary>The proxy of a character in the field with its updates (FindProxyObjectByOwner), else null.</summary>
    public ProxyGameObj PlayerProxy(long characterId) => playerProxies.ByCharacter(characterId);

    /// <summary>What UIPopUpMenu::FUN_141a7eb60 (uipartydialog.cpp:2064) reads of a player's proxy, as a user block; null
    /// without a proxy. The own character has one.</summary>
    public UserBlock ProxyUser(long characterId) => ProxyUser(playerProxies.ByCharacter(characterId));
    /// <summary>The same for FindProxyObjectByName.</summary>
    public UserBlock ProxyUserByName(string name) => ProxyUser(playerProxies.ByName(name));
    static UserBlock ProxyUser(ProxyGameObj p) => p == null ? null : new UserBlock
    {
        AccountId = p.AccountId, CharacterId = p.CharacterId, Name = p.Name, Picture = p.Picture, Motto = p.Motto,
        Level = p.Level, JobCode = p.JobCode, Job = p.Job,
        AchievementCombat = p.AchievementCombat, AchievementAdventure = p.AchievementAdventure, AchievementLifestyle = p.AchievementLifestyle,
    };

    /// <summary>A player's proxy was removed (ProxyGameObj command 4), by character id: the windows' vfunc_4
    /// (UIEntityEventDispatcher, uientityeventlistener.cpp:159).</summary>
    public event Action<long> PlayerProxyRemoved;

    /// <summary>CProxyGameObject's home fields from its 0x7E add (scenestategame.cpp:11340-11355): m_b4 the home map, m_b8 the
    /// plot, m_bc the apartment, m_c0 the home name, m_48 the account; the home visit's kind 8 move (FUN_1418fd740 default,
    /// uicommon.cpp:537) reads them. Null for a character without a proxy.</summary>
    public Ms2.Ui.Hud.FieldProxyHome? FieldProxyHome(long characterId) => playerProxies.ByCharacter(characterId) is { } p
        ? new Ms2.Ui.Hud.FieldProxyHome(p.HomePlotMapId, p.HomePlotNumber, p.HomeApartmentNumber, p.HomeName ?? "", p.AccountId) : null;

    static Ms2.Ui.AchieveData.Background trophyData;
    static string trophyDataDir;

    /// <summary>The trophy data read (Xml achieve/*.xml), once per data folder on a pool thread, started here (entering the
    /// game server, behind the loading screen; the first Achieve packet comes with the field enter). A read that threw is read
    /// again at the next session, as the read at the first Achieve packet was.</summary>
    static Ms2.Ui.AchieveData.Background TrophyData()
    {
        string dir = Settings.DataDir;
        if (trophyData != null && trophyDataDir == dir && !trophyData.Faulted) return trophyData;
        trophyDataDir = dir;
        // the session's pack set is taken here: PackSet.Shared on the pool thread could replace a newer data folder's set
        Ms2.Formats.Pack.PackSet packs = null;
        Exception missing = null;
        try { packs = Ms2.Formats.Pack.PackSet.Shared(dir); } catch (Exception e) { missing = e; }
        return trophyData = new Ms2.Ui.AchieveData.Background(() => packs ?? throw missing);
    }

    /// <summary>The trophy data with its load order (GetListFromTable walks it), from <see cref="TrophyData"/>.</summary>
    static Ms2.Ui.AchieveBook AchieveBook()
    {
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var data = TrophyData();
            bool done = data.Done;
            var (t, order, ms) = data.Result;
            GD.Print($"live: trophy data {t.Count} trophies, read in {ms:0} ms on a pool thread{(done ? "" : $", waited {t0.ElapsedMilliseconds} ms")}");
            return new Ms2.Ui.AchieveBook(t, order);
        }
        catch (Exception e) { GD.Print($"live: trophy data unavailable ({e.Message})"); return new Ms2.Ui.AchieveBook(new Dictionary<int, Ms2.Ui.AchieveData>()); }
    }

    /// <summary>The CharacterInfo answers (0x78, UIPCInfoDialog::vfunc_79) for the other player's character window; live only.</summary>
    public event Action<CharacterInfoAnswer> CharacterInfoReceived;
    /// <summary>The NpcTalk packets (0x4B, UITalkManager::OnTalkPacket) for the talk window; live only.</summary>
    public event Action<NpcTalkMessage> NpcTalkReceived;
    /// <summary>The talk window's NpcTalk (0x22) and Quest (0x29) sends.</summary>
    public void SendTalk(Ms2.Net.Wire.IOutPacket packet) => Send(packet);
    /// <summary>UITalkManager::GetTalking() != 0: a talk with an npc is open (set by the field's talk).</summary>
    public Func<bool> IsTalking = () => false;
    /// <summary>A dialog opened from the talk ends it: UITalkManager::SendNpcTalkMode0 (NpcTalk 0) and the talk's state clears.</summary>
    public void EndTalk() { SendTalk(new NpcTalkEndRequest()); TalkEnded?.Invoke(); }
    /// <summary>UITalkManager::SendNpcTalkMode0 (uitalkcinematic.cpp:1439): nothing without a talk; a talk without an npc
    /// (FUN_141b213c0) sends nothing, any other sends NpcTalk 0; both reset the talk.</summary>
    public void EndTalkMode0()
    {
        if (!IsTalking()) return;
        if (TalkNpcId != 0) SendTalk(new NpcTalkEndRequest());
        TalkEnded?.Invoke();
    }
    public event Action TalkEnded;
    /// <summary>The talk's state cleared (m_nTalking 0): by a talk end of ours, the server's close, the npc leaving or its range, or the field's end.</summary>
    public event Action TalkOver;
    /// <summary>UITalkManager::ResetTalk (uitalkcinematic.cpp:1507-1540), which every talk end runs with or without a window: the reward list
    /// empties too (m_reward, :1537), so what this talk gave is not on the next one's reward page.</summary>
    public void RaiseTalkOver() { ResetOwnTalk(); talkRewards?.Reward.Clear(); TalkOver?.Invoke(); }
    /// <summary>The Shop packets (0x51, UIShopDialog::OnShopPacket) for the npc shop; live only.</summary>
    public event Action<ShopPacket> ShopReceived;
    /// <summary>The system shop open result (0xA1, CSceneStateGame::OnSystemShop); live only.</summary>
    public event Action<SystemShopPacket> SystemShopReceived;
    /// <summary>A merat market buy answer (0x6C modes 0x1e / 0x1f, CMeratMarketMan::OnBuySucceeded / OnBuyFailed); live only.</summary>
    public event Action<MeretMarketPacket> MeretMarketReceived;
    /// <summary>The other merat market answers (0x6C, CMeratMarketMan::OnMeretMarket), decoded; live only. No dialog reads them yet.</summary>
    public event Action<MeretMarketBrowse> MeretMarketBrowseReceived;
    /// <summary>The last decoded merat market answer of each mode the client handles, kept for the market's later port.</summary>
    public readonly Dictionary<byte, MeretMarketBrowse> MeretMarketLast = new();
    /// <summary>CMeratMarketMan's held products (the seller's own listings), applied before the answer's dialogs see it.</summary>
    public readonly Ms2.Ui.Shop.MeratHeldProducts MeratHeld = new();
    /// <summary>CAdBannerManagerCli: the ad banners of the last BannerList.</summary>
    public readonly Ms2.Ui.Shop.AdBannerStore AdBanners = new();
    /// <summary>The game connection closed: a run waiting for an answer cannot get it.</summary>
    public event Action GameLinkLost;
    /// <summary>SendMeretMarketMode30 (0x39, sub-mode 0x1e): one queued merat market purchase.</summary>
    public bool SendMeretMarketBuy(MeretMarketBuy buy) { if (game == null) return false; Send(new MeretMarketBuyRequest(buy)); return true; }
    /// <summary>An item merge packet (0x74, CSceneStateGame::OnItemFusion); the item body of modes 5/6 is left in the reader.</summary>
    public event Action<ItemMergePacket, Maple2.PacketLib.Tools.ByteReader> ItemMergeReceived;
    /// <summary>PetSkinBadge: the pet extraction answer (UIPetExtractionScrollDialog::vfunc_79 @0x140e712e0).</summary>
    public event Action<Ms2.Net.Packets.PetSkinBadge> PetSkinBadgeReceived;
    /// <summary>An item dismantle packet (0x96, CItemBreakManager::OnItemDismantlePacket).</summary>
    public event Action<ItemDismantlePacket> ItemDismantleReceived;
    /// <summary>A Change Attributes packet (UIItemRemakeOptionDialog::vfunc_79); the item body of kinds 1, 2 and 6 is left in the
    /// reader.</summary>
    public event Action<ChangeAttributesPacket, Maple2.PacketLib.Tools.ByteReader> ChangeAttributesReceived;
    /// <summary>The Change Attributes window's sends (SendOp ChangeAttributes); live only.</summary>
    public void SendChangeAttributes(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The Change Attributes scroll window's packets (RecvOp ChangeAttributesScroll), the item body left in the reader.</summary>
    public event Action<ChangeAttributesScrollPacket, Maple2.PacketLib.Tools.ByteReader> ChangeAttributesScrollReceived;
    /// <summary>The Change Attributes scroll window's sends (SendOp ChangeAttributesScroll); live only.</summary>
    public void SendChangeAttributesScroll(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The socket unlock scroll window's packets (RecvOp ItemSocketScroll); type 2's body left in the reader.</summary>
    public event Action<ItemSocketScrollPacket, Maple2.PacketLib.Tools.ByteReader> ItemSocketScrollReceived;
    /// <summary>The socket unlock scroll window's sends (SendOp ItemSocketScroll); live only.</summary>
    public void SendItemSocketScroll(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The socket system window's results (RecvOp ItemSocketSystem), read whole by <see cref="ItemSocketSystemPacket.Read"/>.</summary>
    public event Action<ItemSocketSystemPacket> ItemSocketSystemReceived;

    /// <summary>CSceneStateGame::OnItemSocketSystem (@0x14173f550, scenestategame.cpp): with the window open or not, op 9 puts the
    /// gem in the slot of the item's socket (SetGemInfo) and op 11 takes it out (RemoveGem); the item is the bag's or a worn
    /// one (FUN_141425750), nothing without it or its socket.</summary>
    void ApplySocketGem(ItemSocketSystemPacket p)
    {
        if (p.Op is not (ItemSocketSystemOp.EquipGemResult or ItemSocketSystemOp.UnequipGemResult)) return;
        var item = Items.Get(p.Uid) ?? Me.Equips?.FirstOrDefault(w => w != null && w.Uid == p.Uid);
        if (item?.Socket is not { } socket) return;
        if (p.Op == ItemSocketSystemOp.EquipGemResult) socket.SetGemInfo(p.Slot, p.Gem);
        else socket.RemoveGem(p.Slot);
    }
    /// <summary>The socket system window's sends (SendOp ItemSocketSystem); live only.</summary>
    public void SendItemSocketSystem(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The transparency gem setting window's send (SendOp BadgeEquip mode 3); live only.</summary>
    public void SendGemSetting(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The repacking scroll window's packets (RecvOp ItemRepackage); type 2's body left in the reader.</summary>
    public event Action<ItemRepackPacket, Maple2.PacketLib.Tools.ByteReader> ItemRepackReceived;
    /// <summary>The repacking scroll window's sends (SendOp ItemRepack); live only.</summary>
    public void SendItemRepack(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The exchange scroll window's packets (RecvOp ItemExchange).</summary>
    public event Action<ItemExchangePacket> ItemExchangeReceived;
    /// <summary>The exchange scroll window's sends (SendOp ItemExchangeScroll); live only.</summary>
    public void SendItemExchangeScroll(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The extraction scroll window's packets (RecvOp GlamourAnvil).</summary>
    public event Action<ItemExtractionPacket> ItemExtractionReceived;
    /// <summary>The extraction scroll window's sends (SendOp ItemExtractionScroll); live only.</summary>
    public void SendItemExtractionScroll(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The unlimited enchant window's packets (RecvOp LimitBreak); modes 0 and 1 leave their item body in the reader.</summary>
    public event Action<LimitBreakPacket, Maple2.PacketLib.Tools.ByteReader> LimitBreakReceived;
    /// <summary>The unlimited enchant window's sends (SendOp LimitBreak); live only.</summary>
    public void SendLimitBreak(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The GM item create window's RequestItemCreate (UIItemOptionCreateDialog FUN_1412d2e50); the server answers a GM only.</summary>
    public void SendItemCreate(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>RecvOp TransferEnchant (0x104): the enchant transform window's result, its body unread (vfunc_79 @0x140c3d3d0).</summary>
    public event Action TransferEnchantReceived;
    /// <summary>The enchant transform window's send (SendOp TransferEnchant); live only.</summary>
    public void SendTransferEnchant(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>A script talk without an npc (NpcTalk sets it): npc id, script id; true when the script exists.</summary>
    public Func<int, int, bool> BeginScriptTalk;
    /// <summary>The merge dialogs' sends (ItemMerge 0x3F, UIItemMergeOptionDialog / UIItemMergeRevertDialog); live only.</summary>
    public void SendItemMerge(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>RequestItemBox (0x1A, UIItemMultiOpenBoxDialog::vfunc_15 @0x140c3f8a0).</summary>
    public void SendItemBox(Ms2.Net.Packets.ItemBoxRequest request) { if (game != null) Send(request); }
    /// <summary>SendOp ItemDismantle (0x5A): the CItemBreakManager sends (itembreakmanager.cpp:321-451).</summary>
    public void SendItemDismantle(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The item rename's send (NameChange, UIInventoryDialog::FUN_14199b4e0).</summary>
    public void SendItemRename(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>The npc shop's sends (Shop 0x28).</summary>
    public void SendShop(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    public void SendBeauty(Ms2.Net.Wire.IOutPacket packet) { if (game != null) Send(packet); }
    /// <summary>CNpc::OpenTalkUi / CloseTalkUi (unit_14108e1e0_npcactorandvibrate.cpp:1350): talk UI dialog id (0x4e3b shop).</summary>
    public event Action<int> TalkUiOpen, TalkUiClose;
    public void RaiseTalkUiOpen(int dialogId) => TalkUiOpen?.Invoke(dialogId);
    public void RaiseTalkUiClose(int dialogId) => TalkUiClose?.Invoke(dialogId);
    Ms2.Ui.Hud.TalkUiGate talkUi;
    /// <summary>UITalkManager's talk ui checks (uitalkcinematic.cpp:1419-1426): the dialog's can-open test and the shop's close; the HUD fills the state hooks.</summary>
    public Ms2.Ui.Hud.TalkUiGate TalkUi => talkUi ??= new Ms2.Ui.Hud.TalkUiGate { CloseDialog = RaiseTalkUiClose };
    Ms2.Ui.Hud.TalkDialogQueue talkDialogs;
    /// <summary>UITalkManager's m_openedDialogs and OpenOrQueueDialog (uitalkcinematic.cpp:1917-1942): the manager is a singleton, so the
    /// queue outlives the talk window and the HUD; the HUD fills the hooks and the talk window calls OpenPending.</summary>
    public Ms2.Ui.Hud.TalkDialogQueue TalkDialogs => talkDialogs ??= new Ms2.Ui.Hud.TalkDialogQueue();
    /// <summary>NpcTalk mode 3 sub 4 (FUN_141b1eb90): open the named dialog with its argument.</summary>
    public event Action<string, string> TalkDialogOpen;
    /// <summary>The field object id of the npc the open talk is with (0 when none). Packets that carry the talk npc take
    /// <see cref="TalkNpcDataId"/> instead.</summary>
    public int TalkNpcId;
    /// <summary>GetTalkNpc's data row: the npc table row of <see cref="TalkNpcId"/>, null when no talk is open.</summary>
    public Ms2.Formats.World.NpcRow TalkNpcRow => TalkNpcId != 0 ? remote?.NpcRowOf(TalkNpcId) : null;
    /// <summary>UITalkManager::GetTalkNpcId (@0x141b212f0) = CNpc::GetNpcId, else in a talk without an npc m_nSpecialNpc: the npc
    /// data id of the open talk (0 when none), the id
    /// the enchant (uiitemenchantdialog.cpp:567, 748) and merge option (uiitemmergeoptiondialog.cpp:1033) talk reports send.</summary>
    public int TalkNpcDataId => TalkNpcRow?.Id ?? (TalkWithoutNpc() ? TalkSpecialNpc() : 0);
    /// <summary>UITalkManager::FUN_141b213c0 (uitalkcinematic.cpp:1789): m_nSpecialNpc &gt; 0 or the talk flags' 0x10, a talk
    /// without an npc (NpcTalk fills it).</summary>
    public Func<bool> TalkWithoutNpc = () => false;
    /// <summary>UITalkManager::m_nSpecialNpc: the npc id a talk without an npc shows, 0 otherwise (NpcTalk fills it).</summary>
    public Func<int> TalkSpecialNpc = () => 0;
    public void RaiseTalkDialogOpen(string dialog, string argument) => TalkDialogOpen?.Invoke(dialog, argument);
    /// <summary>NpcTalk mode 3 sub 3 (MovePlayer, uitalkcinematic.cpp:1083-1093): portal id and the talk NPC's object id.</summary>
    public event Action<int, uint> TalkMovePlayer;
    public void RaiseTalkMovePlayer(int portalId) => TalkMovePlayer?.Invoke(portalId, (uint)TalkNpcId);
    /// <summary>The party window's and the popup menu's sends (Party 0x2C, RoomDungeon, DungeonReward, Club).</summary>
    public void SendParty(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>The quick slot edits (KeyTable 0x3A, modes 3 and 5).</summary>
    public void SendKeyTable(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>CGroupChatManager's sends (GroupChat 0x4C).</summary>
    public void SendGroupChat(Ms2.Net.Wire.IOutPacket packet) => Send(packet);
    int groupChatPackets;   // the scripted run's count of GroupChat packets read

    /// <summary>CPartyManager::SendPartyMode2 (partymanager.cpp:743): the answer to the last invite, with its name and kind.</summary>
    public void AnswerPartyInvite(int answer)
    {
        GD.Print($"live: party invite answer {answer}");
        Send(new PartyInviteAnswer(Party.PartyName, answer, Party.PartyKind));
    }
    /// <summary>The chat window's UserChat (0x11) sends (FUN_141276f80).</summary>
    public void SendChat(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>The chat commands' own sends (CUserCommandCli: Party, RequestHome, SuperWorldChat).</summary>
    public void SendUserCommand(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>The own pc opened a talk with this npc: it stops walking until its next block (<see cref="Ms2.Net.Replay.NpcTalkRange.Step"/>).</summary>
    public void HoldNpcForTalk(int objectId) => remote?.HoldNpcForTalk(objectId);
    /// <summary>The field's live npcs (by FieldAddNpc), for the talk; empty before the field is built.</summary>
    public IEnumerable<FieldNpcs.Placed> TalkNpcs => remote?.TalkNpcs ?? Enumerable.Empty<FieldNpcs.Placed>();
    /// <summary>The talk key's nearest npc search over the live npcs (<see cref="RemoteLayer.NearestTalkNpc"/>), no allocation.</summary>
    public FieldNpcs.Placed NearestTalkNpc(int friendly, Vector3 me, Vector3 face, float range, bool frontOnly) =>
        remote?.NearestTalkNpc(friendly, me, face, range, frontOnly);
    /// <summary>The field's other players (the remote layer's), none before the field is built.</summary>
    public IEnumerable<RemoteLayer.Pc> FieldPcs => remote?.Pcs ?? Enumerable.Empty<RemoteLayer.Pc>();
    /// <summary><see cref="FieldPcs"/> without the iterator (the chat balloons ask every frame).</summary>
    public RemoteLayer.PcWalk FieldPcsNow => remote?.PcsNow ?? default;
    /// <summary><see cref="RemoteLayer.AwaitsDress"/>: a player of that name is here and its body still comes.</summary>
    public bool AwaitsDress(string name) => remote?.AwaitsDress(name) ?? false;
    /// <summary>The other pcs the field shows now, as the minimap's proxies read them.</summary>
    public IEnumerable<RemoteLayer.ShownPc> ShownPcs => remote?.ShownPcs ?? Enumerable.Empty<RemoteLayer.ShownPc>();
    /// <summary>Adds the other pcs' roots (field space) to the list: <see cref="RemoteLayer.AddPcPositions"/>.</summary>
    public void AddPcPositions(List<Ms2.Formats.Model.Vec3> into) => remote?.AddPcPositions(into);
    /// <summary>Another pc entered the field (UIMinimapDialog::vfunc_3) or left it (vfunc_4, by object id); a new field's
    /// layer starts empty.</summary>
    public event Action<RemoteLayer.ShownPc> FieldPcShown;
    public event Action<int> FieldPcLeft;
    /// <summary>Another pc's ~PC ran, by name (<see cref="RemoteLayer.PcDestroyed"/>).</summary>
    public event Action<string> FieldPcDestroyed;
    /// <summary>A field pc with PvP points (own or other) had an hp change: PC::vfunc_74 (pc.cpp:1498-1507), by character id
    /// with the current and max hp; the observer dialog's SetFighterHp.</summary>
    public event Action<long, long, long> FieldPvpHpChanged;
    /// <summary>OnRevival of the own actor runs MyPC::StopObserving (scenestategame.cpp:7399-7402), after its vfunc_59(0x18).</summary>
    public event Action OwnRevivalStopsObserving;
    /// <summary>The remote layer's tomb tag pass (the own magics register their areas into it), null before the field is built.</summary>
    public Ms2.Ui.Hud.TombTagPass TombTags => remote?.TombTags;
    static readonly Ms2.Formats.Options.GameOption.Battle ownTextBattle = new();   // the defaults, while no options file is loaded

    /// <summary>The own FieldAddUser object id, -1 before it.</summary>
    public int SelfObjectId => selfObject;

    /// <summary>DAT_143ab2820, the account id of the login.</summary>
    public long OwnAccountId => accountId;

    /// <summary>NotifyActiveMyCodiTab (scenestategame.cpp:8686): fired when ItemUse mode 5 activates the own codi tab.</summary>
    public event Action<long, long> OwnCodiTabActivated;
    /// <summary>NotifyChangeActiveMyCodiTab (equipment.cpp:2052): fired when the own codi tab active state flips.</summary>
    public event Action<bool> OwnCodiTabActiveChanged;
    bool? ownCodiActive;

    /// <summary>ItemUse mode 5, CSceneStateGame::OnActiveCodiTab (scenestategame.cpp:8662, 0x14173c2d0): the player's layer
    /// period (SetLayerPeriod); for the own player updates CodiStart/CodiEnd, redresses, shows the completion box
    /// (<see cref="CodiTab.CompleteKey"/>), posts <see cref="OwnCodiTabActivated"/> (NotifyActiveMyCodiTab :8686), and
    /// fires <see cref="OwnCodiTabActiveChanged"/> if the active state changed.</summary>
    void ActiveCodiTab(CodiTab t)
    {
        if (t.ActorId != selfObject) { remote?.ActiveCodiTab(t); return; }
        long now = ServerTime;
        bool wasActive = ownCodiActive ?? WornEquips.OutfitShown(CodiFeature(), Me.CodiStart, Me.CodiEnd, now);
        Me.CodiStart = t.Start; Me.CodiEnd = t.End;
        bool nowActive = WornEquips.OutfitShown(CodiFeature(), Me.CodiStart, Me.CodiEnd, now);
        ownCodiActive = nowActive;
        RedressOwn();
        OwnCodiTabActivated?.Invoke(t.Start, t.End);
        if (nowActive != wasActive) OwnCodiTabActiveChanged?.Invoke(nowActive);
        string key = t.CompleteKey(out int days);
        if (key == null) return;
        string text = Ms2.Ui.Hud.MessageBoxData.CommonByKey(key) ?? "";
        if (key == CodiTab.PeriodKey) text = Ms2.Quest.ClientFormat.Format(text, days);
        Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(text, 0, null, "");
    }
    /// <summary>The other player whose PC body the ray hit (<see cref="RemoteLayer.PopupTargetOf"/>); null without the field.</summary>
    public (int ObjectId, Ms2.Ui.Hud.PopupMenuTarget Target)? PopupTargetOf(ulong colliderId, Func<long, string, string> profileImage) =>
        remote?.PopupTargetOf(colliderId, profileImage);
    /// <summary>The same by the player's object id.</summary>
    public Ms2.Ui.Hud.PopupMenuTarget PopupTargetOf(int objectId, Func<long, string, string> profileImage) => remote?.PopupTargetOf(objectId, profileImage);

    /// <summary>The place (vfunc_18) of the player or pet the field menu is open on, by object id; null when it is not in the field.</summary>
    public System.Numerics.Vector3? PopupTargetPlace(int objectId) => remote?.PositionOf(objectId) ?? remote?.NpcPositionOf(objectId);

    /// <summary>The other player of a character id as the couple cast reads it (<see cref="RemoteLayer.CouplePeerOf"/>).</summary>
    public Ms2.Ui.Skills.CouplePeer CouplePeerOf(long characterId) => remote?.CouplePeerOf(characterId);

    /// <summary>
    /// WorldService::FUN_141bd1530 (worldservice_1.cpp:6210): the field's user object with this character id, here whether
    /// the field's users (FieldAddUser, kept by the tracker) hold one. False before the field is built.
    /// </summary>
    public bool UserInField(long characterId) => remote?.Tracker.Snapshot().Any(a => a.Add?.User?.CharacterId == characterId) ?? false;
    /// <summary>FindProxyObjectByOwner (worldservice): the field's other user with this character id (FieldAddUser); null = none.</summary>
    public UserBlock OtherUserInField(long characterId) => remote?.Tracker.Snapshot().FirstOrDefault(a => a.Add?.User?.CharacterId == characterId)?.Add.User;

    /// <summary>
    /// CreateQuestByType (questmanager_2.cpp:803-830) makes a quest for the id: the client's quest data has it (FUN_14074bc90 gives
    /// type 11 without) and its type is one of 0-10. The login quest list (OnQuest mode 0x16) reads a record's progress only then.
    /// </summary>
    static bool HasQuestData(int id)
    {
        try { return NpcTalk.ClientQuests(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Quest(id) is { Type: >= 0 and <= 10 }; }
        catch (Exception e) { GD.Print($"live: quest data unavailable ({e.Message})"); return true; }
    }

    QuestMessage ReadQuest(Ms2.Net.Wire.RawPacket p)
    {
        var q = QuestMessage.Read(p.Reader(), HasQuestData);   // CQuestManager::OnQuest (questmanager_2.cpp:942); no ExpectEnd: the client ignores trailing bytes
        if (q is QuestMessage.Load { Skipped.Count: > 0 } l)
            GD.PushWarning($"live: login quest list: no quest data for {l.Skipped[0]}, so the client misreads the rest of this list " +
                           $"({l.Quests.Count} quests kept, {l.Skipped.Count} records skipped{(l.Overrun ? ", read past the end" : "")})");
        return q;
    }

    public static void Attach(Node parent)
    {
        if (!Enabled || Instance != null) return;
        parent.AddChild(Instance = new LiveSession { Name = "LiveSession", ProcessMode = ProcessModeEnum.Always });
        Ms2.Ui.InputBlock.ConnectionHeld = static () => Instance is { } s && (s.game is { Resuming: true } || s.KeepsField);
        WorldIdleTimer.Current = Instance.IdleTimer;   // WorldService::GetInstance() for the callers outside the session
        Field.Built += Instance.OnFieldBuilt;
        ProfileImageService.Attach(Instance);
        BannerImageService.Attach(Instance);
        ProfileImageService.Images.Arrived += Instance.PictureArrived;
    }

    public override void _ExitTree()
    {
        Field.Built -= OnFieldBuilt;
        ProfileImageService.Images.Arrived -= PictureArrived;
        if (boardMarksReady != null) ProfileImageService.Marks.Ready -= boardMarksReady;     // static events: the boards' fill
        if (boardImagesReady != null) ProfileImageService.Images.Ready -= boardImagesReady;  // must not outlive the session
        UnhookOwnRideLook();
        ClearOwnRideLook();
        displayRanking?.Clear();
        exitCts.Cancel();
        FreeOldLayers(all: true);
        CancelPendingMove();
        StopGuide();
        Ms2Godot.FieldAudio.EndCutSceneHold();   // nor a cut scene's sound fade out
        Ms2.Ui.FieldMoveCover.Lower();        // no field move outlives the session
        Ms2.Net.Packets.TermTagStore.Instance.Clear();   // CSceneStateMulti::OnLeave (scenestatemulti.cpp:370)
        StopCombatEffects();                  // nor a time scale change
        ResetReconnect();
        mentoring?.ClearRoles();
        ProfileImageService.CancelRankings();
        ProfileImageService.CancelUploads();
        ProfileImageService.ReleaseProductIcons();
        ProfileImageService.ReleaseFieldBanners();
        ProfileImageService.ReleaseLooks();
        BannerImageService.ReleaseAll();
        AdBanners.Clear();
        gameRanking?.Clear();
        Ms2Godot.World.HouseLayout.Clear();   // the loaded house layout plan is the session's (a logout or an account switch drops it)
        game?.Dispose(); login?.Dispose();
        if (Instance == this) Instance = null;
        if (WorldIdleTimer.Current == idleTimer) WorldIdleTimer.Current = null;
    }

    /// <summary>The server's LoginResult when the last login was refused (null when it failed otherwise or succeeded).</summary>
    public LoginResult LastLoginRefusal { get; private set; }
    /// <summary>True when the last login/server-list attempt received VersionResult (box 0x214 "forcelogin" already shown).</summary>
    public bool LastVersionMismatch { get; private set; }
    /// <summary>True when the player cancelled the "waitingticketdialog" queue box during the last login attempt.</summary>
    public bool LastWaitingTicketCancelled { get; private set; }

    /// <summary>
    /// Login and the character list; the list replaces the stub list. The id and password come from the client's login
    /// dialog (UILoginDialog::SendLoginRequest, uilogindialog.cpp:204-246) unless MS2_LIVE_ACCOUNT overrides them. False
    /// when the server refuses.
    /// </summary>
    public Task<bool> LoginAsync(string id = null, string password = null) => LoginAsync(id, password, false);

    /// <summary>
    /// The character list's server list button on the KMS client's platform (vfunc_1 4): UICharacterListDialog::OnEndPopdown
    /// with m_1d4 0x620001a sends RequestServerList on the login connection and goes to the lobby's server scene
    /// (uicharacterlistdialog.cpp:1644-1648, CSceneStateMulti::ExitToServerList, scenestatemulti.cpp:529-535). That scene opens
    /// the server list dialog (UISceneLobbyServer::OnLoadInit, uiscenelobbyselect.cpp:516-520), whose OnLoadComplete on this
    /// platform connects at once (uiserverlistdialog.cpp:346-371): the saved server and channel picked from the list it keeps
    /// (BuildServerList, FUN_141ad2560), ConnectTo closing the old connection first (networkservice.cpp:465-471), then the
    /// type 2 login and the character list. False when that login fails; the reason is in the same fields as a first login's.
    /// </summary>
    public async Task<bool> ServerListAgainAsync()
    {
        // busy before the first await, so no other request starts on this connection; and the old connection's close from
        // here on is the move: the client's ConnectTo closes it itself right after (networkservice.cpp:465-471), so a reset
        // by the server never reaches window message 0x465 on the server scene
        Busy = true;
        leavingLogin = true;
        var old = login;
        if (old != null && !old.IsClosed && old.Profile.Has(Ms2.Net.Outbound.RequestServerList))
        {
            try { await old.SendAsync(new RequestServerList()); }
            catch (Exception ex) { GD.PushWarning("live: RequestServerList send failed: " + ex.Message); }
        }
        if (LiveCheck) GD.Print("live: RequestServerList sent; the server list connects again");
        return await LoginAsync(null, null, true);
    }

    /// <summary>
    /// The AlreadyLogin box's OK while the lobby is up (UIMessageBox::HandleAlreadyReconnectButton, uimessagebox.cpp:1572-1577):
    /// ConnectToConfiguredServer, the configured login address; its RequestLogin gets the server list dialog's type 2 login with
    /// the kept channel, since the lobby scene is up (vfunc_79 case 9 -> SendLoginRequest, uiserverlistdialog.cpp:578-602).
    /// </summary>
    public Task<bool> ConnectConfiguredAgainAsync() => LoginAsync(null, null, true, true);

    /// <summary>The last ServerList and the login dialog's id and password (DAT_143ab29d8 / DAT_143ab2a28), kept for the server list's next connect.</summary>
    ServerList keptList;
    string keptUser, keptPassword;

    // every server address this session used or was sent (login, the picked server's, the game servers moved to, the web host):
    // the bug-report text shows none of them, also in the log lines that print them
    readonly HashSet<string> serverAddresses = new(StringComparer.OrdinalIgnoreCase);

    void NoteServer(string address) { if (!string.IsNullOrEmpty(address)) lock (serverAddresses) serverAddresses.Add(address); }

    /// <summary>The server addresses this session has seen, for the bug report's log filter (<see cref="Ms2.Ui.DebugInfo.DebugInfoText.FilterLog"/>).</summary>
    public IEnumerable<string> ServerAddresses()
    {
        lock (serverAddresses) return serverAddresses.ToArray();
    }

    // every own character name this session has seen: a renamed or deleted character's old name is still in older log lines
    readonly HashSet<string> ownNames = new(StringComparer.OrdinalIgnoreCase);

    void KeepNames(IEnumerable<CharacterEntry> entries)
    {
        if (entries == null) return;
        foreach (var c in entries) if (c?.User?.Name is { Length: > 0 } n) ownNames.Add(n);
    }

    /// <summary>
    /// The values a pasted log must not carry: the account name and password, the ones MS2_LIVE_ACCOUNT gave, the launcher
    /// ticket and the account's character names (the login and the character list print them).
    /// </summary>
    public IEnumerable<string> LogSecrets()
    {
        var list = new List<string> { keptUser, keptPassword };
        if (TestHooks.Env(Hook.LIVE_ACCOUNT) is { Length: > 0 } env) list.AddRange(env.Split(':', 2));
        list.Add(LaunchArgs().Ticket);
        KeepNames(Session.Characters);
        list.AddRange(ownNames);
        return list;
    }

    public async Task<int> RegisterAsync(string id, string password, CancellationToken ct)
    {
        var args = LaunchArgs();
        string address = args.HasAddress ? args.Host : launchHost;
        int port = args.HasAddress ? args.Port : launchPort;
        if (args.Problem != null || string.IsNullOrEmpty(address) || port <= 0 || !string.IsNullOrEmpty(args.Ticket)) return -1;
        Ms2.Net.ServerDialects.Current = Ms2.Net.ServerDialects.Select(address, args.Dialect);
        using var first = new TcpTransport();
        var answer = await new LoginClient(first).ServerListAsync(address, port, id + "KR", password, machine, ct, registerOnly: true);
        return answer.Registered ? 0 : answer.Refusal is { } refusal ? (int)refusal.State : -1;
    }

    /// <summary>
    /// Type-1 login (UILoginDialog::SendLoginRequest, uilogindialog.cpp:204-246 -> ServerList 0x0B): fetches the
    /// server list on its own connection and remembers the account credentials for UIServerListDialog's type-2 connect.
    /// Returns null on refusal, socket error, or an empty list (LastLoginRefusal / LastConnectError / LastServerListEmpty set).
    /// </summary>
    public async Task<ServerList> FetchServerListAsync(string id, string password)
    {
        Busy = true;
        LastLoginRefusal = null;
        LastConnectError = 0;
        LastServerListEmpty = false;
        LastVersionMismatch = false;
        LastWaitingTicketCancelled = false;
        try
        {
            var args = LaunchArgs();
            if (args.Problem != null) { WarnArgs(args); return null; }
            int port;
            if (args.HasAddress) { host = args.Host; port = args.Port; }
            else { host = launchHost; port = launchPort; }
            if (string.IsNullOrEmpty(host) || port <= 0) { GD.PushWarning("live: no login server"); return null; }
            ResetBalance();
            NoteServer(host);
            Ms2.Net.ServerDialects.Current = Ms2.Net.ServerDialects.Select(host, args.Dialect);   // the login, game and reconnect hellos read in it
            if (Ms2.Net.ServerDialects.Current != Ms2.Net.ServerDialect.Stock) GD.Print($"live: server dialect {Ms2.Net.ServerDialects.Current}");
            string user = id, pass = password ?? "";
            string envAccount = TestHooks.Env(Hook.LIVE_ACCOUNT);
            if (!string.IsNullOrEmpty(envAccount))
            {
                var up = envAccount.Split(':', 2);
                user = up[0];
                pass = up.Length > 1 ? up[1] : "";
            }
            user ??= "";
            login?.Dispose();
            string ticket = args.HasAddress ? args.Ticket : null;
            string machinePath = ticket != null ? ProjectSettings.GlobalizePath("user://machine-id") : null;
            ServerListAnswer listed;
            using (var first = new TcpTransport())
            {
                listed = await new LoginClient(first)
                {
                    Ticket = ticket, MachineIdPath = machinePath,
                    OnVersionResult = ShowVersionResultBox,
                    OnWaitingTicketUpdate = n => ShowWaitingTicketBox(n, first),
                }.ServerListAsync(host, port, user + "KR", pass, machine);
                if (LogPackets) GD.Print($"live: login extensions {DescribeExtensions(first.Session)}, channel load {DescribeLoad(listed.ChannelLoad)}");
            }
            if (listed.Refusal is { } refused) { GD.PushWarning($"live: login refused, state {refused.State} {refused.Message}"); LastLoginRefusal = refused; return null; }
            var list = keptList = listed.List;
            if (listed.ChannelLoad != null) ChannelLoads.Set(listed.ChannelLoad); else ChannelLoads.Clear();
            keptUser = user; keptPassword = pass;
            // ReceiveServerList ends with the login name into the options (uiserverlistdialog.cpp:342), kept or cleared by the save id box
            GameOptions.RememberUserName(user);
            if (list == null || list.Servers.Count == 0)
            {
                GD.PushWarning("live: the server list has no server");
                LastServerListEmpty = true;
                return null;
            }
            return list;
        }
        catch (VersionMismatchException ex)
        {
            LastVersionMismatch = true;
            GD.PushWarning("live: version mismatch: " + ex.Message);
            return null;
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            LastConnectError = (int)ex.SocketErrorCode;
            GD.PushWarning($"live: login connect failed, socket error {LastConnectError}: {ex.Message}");
            return null;
        }
        catch (Exception ex) { GD.PushWarning("live: login failed: " + ex.Message); return null; }
        finally { Ms2.Ui.SessionBoxes.CloseWaitingTicket(); Busy = false; }
    }

    /// <summary>
    /// Type-2 login (UIServerListDialog::ConnectToServer @0x141ad2380, uiserverlistdialog.cpp:502-625) to the chosen
    /// server and channel. Populates Session.Characters on success; sets LastLoginRefusal / LastConnectError on failure.
    /// </summary>
    public async Task<bool> ConnectServerAsync(ServerList list, string serverName, int serverId, int channel,
        string serverHost, ushort serverPort, bool configured = false)
    {
        Busy = true;
        LastLoginRefusal = null;
        LastConnectError = 0;
        LastVersionMismatch = false;
        LastWaitingTicketCancelled = false;
        try
        {
            var args = LaunchArgs();
            if (args.Problem != null) { WarnArgs(args); return false; }
            int port = args.HasAddress ? args.Port : launchPort;
            string user = keptUser ?? "";
            string pass = keptPassword ?? "";
            string ticket = args.HasAddress ? args.Ticket : null;
            string machinePath = ticket != null ? ProjectSettings.GlobalizePath("user://machine-id") : null;
            var entry = list?.Servers.FirstOrDefault(s => s.Name == serverName) ?? list?.Servers.FirstOrDefault();
            var channels = entry != null ? new SortedSet<ushort>(entry.Channels).ToArray() : Array.Empty<ushort>();
            Session.ServerId = serverId;
            Session.Channel = channel;
            pickedServer = serverName ?? entry?.Name ?? "";
            channelTabs = channels;
            if (configured) (serverHost, serverPort) = (host, (ushort)port);
            else serverHost = GameClient.HostOf(serverHost, host);   // a 0.0.0.0 world address means the login host (ConnectToServer's ConnectTo)
            if (string.IsNullOrEmpty(serverHost) || serverPort == 0) { GD.PushWarning("live: the picked server has no address"); return false; }
            NoteServer(serverHost);
            // the single-server auto pick skips the dialog, but the client's list always goes through UIServerListDialog::ReceiveServerList,
            // which writes the list's type as the live type name (uiserverlistdialog.cpp:314); the feature levels stay the start type's
            if (list != null) LobbyFeatures.SetServerTypeName(list.EnvName);
            if (LiveCheck) GD.Print($"live: server list {list?.Servers.Count ?? 0} server(s), picked {serverId} channel {channel} of {channels.Length}, login at {ShownEndpoint(serverHost, serverPort)}");
            if (LiveCheck) GD.Print($"live: server list type {LobbyFeatures.ServerType} (live name, id {LobbyFeatures.ServerTypeId}); feature levels stay the start type's: {LobbyFeatures.StartServerType}; DirectQuestFindParty {(LobbyFeatures.IsEnabled(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), FeatureTable.Names[0xdc - 1]) ? "on" : "off")}");
            // UIServerListDialog (uiserverlistdialog.cpp:368): CGameRankingCli::Clear on server selection/connect
            ProfileImageService.CancelRankings();
            ProfileImageService.CancelUploads();
            BannerImageService.ReleaseAll();
            AdBanners.Clear();
            gameRanking?.Clear();
            ResetBalance();
            login?.Dispose();
            UseLogin(new TcpTransport());
            var o = await new LoginClient(login)
            {
                Ticket = ticket, MachineIdPath = machinePath, Channel = (short)channel,
                OnVersionResult = ShowVersionResultBox,
                OnWaitingTicketUpdate = n => ShowWaitingTicketBox(n, login),
            }.LoginAsync(serverHost, serverPort, user + "KR", pass, machine);
            if (!o.Success) { GD.PushWarning($"live: login refused, state {o.Result.State} {o.Result.Message}"); LastLoginRefusal = o.Result; return false; }
            accountId = o.Result.AccountId;
            try
            {
                string dataLocale = !string.IsNullOrEmpty(Settings.DataDir) && System.IO.Directory.Exists(Settings.DataDir) ? Ms2.Ui.LobbyFeatures.LocaleOf(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)) : null;
                if (Ms2.Ui.LobbyFeatures.MismatchWarning(login.Profile.IsGms2, dataLocale) is { } mismatch) GD.PushWarning("live: " + mismatch);
            }
            catch (Exception ex) { GD.Print("live: data/server check skipped: " + ex.Message); }
            if (o.Endpoint is { } ugc)
            {
                ProfileImageService.Images.Host = ugc.Host;
                ProfileImageService.Marks.Host = ugc.Host;
                ProfileImageService.Wedding.Host = ugc.Host;
                ProfileImageService.ProductIcons.Host = ugc.Host;
                ProfileImageService.Looks.Host = ugc.Host;
                NoteServer(ugc.Host);
                ProfileImageService.Images.UploadBase = ugc.UploadBase;
                GD.Print($"live: web host {ShownAddress(ugc.Host)}, uploads {(ugc.UploadBase.Length > 0 ? "on" : "off")}");
            }
            Session.AccountId = user;
            Session.Characters = o.Characters.ToList();
            KeepNames(Session.Characters);
            if (o.CharacterLimit > 0) CharacterLimit = o.CharacterLimit;
            if (o.CharacterRows > 0) CharacterRows = o.CharacterRows;
            CheckNames = o.CheckNames;
            LoginNotice.Clear();
            userValues?.Clear();   // the previous account's values (kind 900 attendance) must not decide this account's notice
            foreach (var ge in o.GameEvents) LoginNotice.Apply(ge);
            LobbyMap.Clear();
            foreach (var ge in o.GameEvents) LobbyMap.Apply(ge);
            CharacterCount.Clear();
            foreach (var ge in o.GameEvents) CharacterCount.Apply(ge);
            ApplyLobbyBurning(o);
            GD.Print($"live: logged in, {o.Characters.Count} character(s): {string.Join(", ", o.Characters.Select(c => c.User.Name))}");
            return true;
        }
        catch (VersionMismatchException ex)
        {
            LastVersionMismatch = true;
            GD.PushWarning("live: version mismatch: " + ex.Message);
            return false;
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            LastConnectError = (int)ex.SocketErrorCode;
            GD.PushWarning($"live: login connect failed, socket error {LastConnectError}: {ex.Message}");
            return false;
        }
        catch (Exception ex) { GD.PushWarning("live: login failed: " + ex.Message); return false; }
        finally { Ms2.Ui.SessionBoxes.CloseWaitingTicket(); Busy = false; }
    }

    async Task<bool> LoginAsync(string id, string password, bool again, bool configured = false)
    {
        ServerList list;
        if (again)
        {
            if (keptList == null) { GD.PushWarning("live: no server list kept to connect again"); return false; }
            list = Ms2.Ui.ServerListPick.WithChannels(keptList, pickedServer, channelTabs);
        }
        else
        {
            list = await FetchServerListAsync(id, password);
            if (list == null) return false;
        }
        var saved = GameOptions.Current.ConnectOption;
        var (choice, pinProblem) = Ms2.Ui.ServerListPick.PickPinned(list, saved.WorldName, saved.ChannelNumber, TestHooks.Env(Hook.LIVE_CHANNEL));
        if (pinProblem != null) { GD.PushWarning(pinProblem); return false; }
        if (choice == null)
        {
            GD.PushWarning("live: the server list has no server");
            LastServerListEmpty = true;
            return false;
        }
        var addresses = choice.Server.Addresses;
        if (addresses.Length == 0) { GD.PushWarning("live: the picked server has no address"); return false; }
        var (serverHost, serverPort) = addresses[System.Random.Shared.Next(addresses.Length)];
        return await ConnectServerAsync(list, choice.Server.Name, choice.ServerId, choice.Channel, serverHost, serverPort, configured);
    }

    /// <summary>The create screen's request goes to the login server; the new character joins the list. Null (logged) when the server refuses.</summary>
    public async Task<CharacterEntry> CreateAsync(CreateCharacter request)
    {
        Busy = true;
        LastRefusal = null;
        try
        {
            var e = await new LoginClient(login).CreateAsync(request);
            Session.Characters.Add(e);
            KeepNames(new[] { e });
            GD.Print($"live: character created: {e.User.Name} id {e.User.CharacterId}");
            return e;
        }
        catch (CharacterCreateRefused ex) { GD.PushWarning("live: " + ex.Message); LastRefusal = ex; return null; }
        catch (Exception ex) { GD.PushWarning("live: create failed: " + ex.Message); return null; }
        finally { Busy = false; }
    }

    /// <summary>
    /// The forced rename (CharacterManagement 5) of <paramref name="characterId"/> and the login server's answer: CharacterList 7
    /// with its code, or the list sent again, which becomes the session's (with its EndList flag). Null when it was not
    /// answered.
    /// </summary>
    public async Task<RenameAnswer> RenameAsync(long characterId, string name)
    {
        Busy = true;
        // the old name and the asked one are both printed below, whatever the answer
        KeepNames(Session.Characters);
        if (!string.IsNullOrEmpty(name)) ownNames.Add(name);
        try
        {
            var a = await new LoginClient(login).RenameAsync(characterId, name);
            if (a.List is { } o)
            {
                Session.Characters = o.Characters.ToList();
                KeepNames(Session.Characters);
                CheckNames = o.CheckNames;
                GD.Print($"live: rename of {characterId} to '{name}': the list again, {o.Characters.Count} character(s): {string.Join(", ", o.Characters.Select(c => c.User.Name))}");
            }
            else
            {
                GD.Print($"live: rename of {characterId} to '{name}': CharacterList 7, code {a.NameChanged.Error}");
                if (a.NameChanged.Error == 1 && Session.Characters?.Find(c => c.User.CharacterId == characterId) is { } e) e.User.Name = a.NameChanged.Name;
            }
            return a;
        }
        catch (Exception ex) { GD.PushWarning("live: rename failed: " + ex.Message); return null; }
        finally { Busy = false; }
    }

    /// <summary>
    /// A character list delete request (CharacterManagement 2 BeginDelete, 3 CancelDelete, 4 ConfirmDelete) and the server's
    /// answer, the CharacterList DeleteEntry, BeginDelete or CancelDelete for that character. The session's list follows it:
    /// DeleteEntry with error 0 drops the entry, BeginDelete with error 0 sets its delete time, CancelDelete with error 0
    /// clears it. A refusal changes nothing here; the dialog shows it. Returns null when the request was not answered.
    /// </summary>
    public async Task<CharacterListMessage> ManageAsync(CharacterIdCommand command, CharacterEntry entry)
    {
        Busy = true;
        try
        {
            long id = entry.User.CharacterId;
            var m = await new LoginClient(login).ManageAsync(command, id);
            if (m.Error != 0)
            {
                GD.Print($"live: {command} of {entry.User.Name} refused: {m.Command} error {m.Error} (time {m.DeleteTime})");
                return m;
            }
            switch (m.Command)
            {
                case CharacterListCommand.DeleteEntry:
                    Session.Characters.RemoveAll(c => c.User.CharacterId == id);
                    if (Session.SelectedIndex >= Session.Characters.Count) Session.SelectedIndex = Math.Max(0, Session.Characters.Count - 1);
                    GD.Print($"live: character deleted: {entry.User.Name} id {id}");
                    break;
                case CharacterListCommand.BeginDelete:
                    entry.DeleteTime = m.DeleteTime;
                    GD.Print($"live: delete pending for {entry.User.Name}, until unix {m.DeleteTime}");
                    break;
                case CharacterListCommand.CancelDelete:
                    entry.DeleteTime = 0;
                    GD.Print($"live: delete of {entry.User.Name} cancelled");
                    break;
            }
            return m;
        }
        catch (Exception ex) { GD.PushWarning($"live: {command} failed: " + ex.Message); return null; }
        finally { Busy = false; }
    }

    static string Describe(ItemMessage m) => m switch {
        ItemMessage.LoadTab t => $"LoadTab {t.Tab} x{t.Items.Count} [{string.Join(", ", t.Items.Select(i => $"{i.Id}@{i.InventorySlot}x{i.Amount}"))}]",
        ItemMessage.Load l => $"Load x{l.Items.Count} [{string.Join(", ", l.Items.Select(i => $"{i.Id}@{i.InventorySlot}x{i.Amount}"))}]",
        _ => m.GetType().Name };

    void ApplyItems(Ms2.Net.Wire.RawPacket p) {
        if (TestHooks.Env(Hook.LIVE_DUMP) == "1") GD.Print("live: item raw " + Convert.ToHexString(p.Body));
        try {
            var r = p.Reader(); var m = ItemMessage.Read(r, Items.Get, game.Profile);
            bool check = LiveCheck || LogPackets;      // the skipped body's check runs in live checks only
            if (check && m is ItemMessage.Remove rm) lastRemovedItem = Items.Get(rm.Uid);
            Items.Apply(m);
            // CItem::ReadFromStream starts a UGC look's downloads before the held notice (scenestategame.cpp:2826-2833)
            if (m is ItemMessage.Add { Item: { } heldAdd } && CubeNotices.Held) RequestUgcItemIcon(heldAdd);
            if (m is ItemMessage.Update { Item: null, Uid: not 0 } u && r.Available != 0) { if (check) CheckSkippedUpdate(r, u.Uid); }
            else if (r.Available != 0) GD.PushWarning($"live: item {Describe(m)} !! {r.Available} bytes left");
            else if (LogPackets) GD.Print("live: item " + Describe(m));
        }
        catch (Exception e) { GD.PushWarning($"live: item packet: {e.Message}"); }
    }

    /// <summary>The bag item the last Remove took out, for <see cref="CheckSkippedUpdate"/> (live checks only; cleared once used).</summary>
    EquipItem lastRemovedItem;

    /// <summary>
    /// OnItemInventory mode 0xe (scenestategame.cpp:2960) reads the body only for an uid that Unk_Inventory::FindItemByUid
    /// (inventory.cpp:561) finds in the bag's item map, which the Remove packet (RemoveItem, inventory.cpp:532) took the item
    /// out of. An equip removes the item from the bag and then sends its bind update before the item is worn, so the client,
    /// and the port, skip that body. In live checks this reads the skipped body against <see cref="ItemReader.SkippedUpdateItem"/>
    /// as a check of the item layout only; nothing is applied.
    /// </summary>
    void CheckSkippedUpdate(Maple2.PacketLib.Tools.ByteReader r, long uid) {
        int skipped = r.Available;
        var known = ItemReader.SkippedUpdateItem(lastRemovedItem, uid, Me);
        lastRemovedItem = null;
        if (known == null) { GD.Print($"live: item Update of {uid}: not in the bag, {skipped} bytes skipped as the client does (no item to check them with)"); return; }
        try { ItemReader.ReadSkippedBody(r, known, game.Profile); }
        catch (Exception e) { GD.PushWarning($"live: item Update of {uid} ({known.Id}): the skipped body does not read: {e.Message}"); return; }
        if (r.Available != 0) GD.PushWarning($"live: item Update of {uid} ({known.Id}): the skipped body of {skipped} bytes reads with {r.Available} bytes left");
        else GD.Print($"live: item Update of {uid} ({known.Id}): not in the bag, {skipped} bytes skipped as the client does; they read as the item's body with 0 bytes left");
    }

    /// <summary>The first model slot of an item for the body layout; Unknown when the item data is missing.</summary>
    static Func<int, EquipSlot> ItemSlotTable() {
        ItemModelSlots slots = null;
        return id => {
            try { return (slots ??= new ItemModelSlots(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), SharedItemTable())).SlotOf(id); }
            catch (Exception e) { GD.Print($"live: item model table unavailable ({e.Message})"); return EquipSlot.Unknown; }
        };
    }

    /// <summary>The per-tab base slot count (FUN_140a66510) from table/constants.xml; the default 48 when the data is missing.</summary>
    static Func<int, int> BaseSlotTable() {
        Func<int, int> t = null;
        return tab => {
            try { t ??= Ms2Godot.Net.BagSlotTable.Load(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)); }
            catch (Exception e) { GD.Print($"live: bag slot table unavailable ({e.Message})"); t = _ => Ms2.Net.Packets.BagSlots.Default; }
            return t(tab);
        };
    }

    static Ms2.Ui.Items.ItemDataTable itemData;
    /// <summary>The item data table the windows read (GameTables.Items, built in the lobby): the packet readers' item kinds and
    /// model slots and the session's own item lookups take their rows from it, so each itemdata file is parsed once per process,
    /// not once per reader.</summary>
    static Ms2.Ui.Items.ItemDataTable SharedItemTable() =>
        Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).Items;
    /// <summary>The table <see cref="ItemDataOf"/> reads, for a worker that reads items ahead of it (its reads are for any
    /// thread); null when the item data is missing. Main thread.</summary>
    internal static Ms2.Ui.Items.ItemDataTable ItemTable() {
        try { return itemData ??= SharedItemTable(); }
        catch (Exception) { return null; }   // ItemDataOf says so at the lookup
    }
    /// <summary>The worn layer of an item (ItemDataTable.WornLayer); null when the item data is missing.</summary>
    public static int? WornLayer(int itemId) {
        try { return (itemData ??= SharedItemTable()).WornLayer(itemId); }
        catch (Exception e) { GD.Print($"live: item data unavailable ({e.Message})"); return null; }
    }

    /// <summary>CreateCube's item checks (cubemapinformationservice_3.cpp:2614-2620): the item's subtype and its install
    /// object's data (GetObjectData(install.objCode)); null without item data, install object or object file.</summary>
    internal static (int Subtype, Ms2.Formats.World.ObjectData Object)? InstallObjectOf(int itemId) {
        var d = ItemDataOf(itemId);
        if (d == null || d.InstallObjCode == 0) return null;
        try {
            var o = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ObjectDataOf(d.InstallObjCode);
            return o == null ? null : (d.Subtype, o);
        }
        catch (Exception e) { GD.Print($"live: object data unavailable ({e.Message})"); return null; }
    }

    /// <summary>The own CEquipment's set name (SetNameWatch); reset per MyPC.</summary>
    readonly Ms2.Ui.Items.SetNameWatch ownSetName = new();
    static Ms2.Ui.Items.SetItemTable setItems;

    internal static Ms2.Ui.Items.SetItemTable SetItemTable() {
        try { return setItems ??= Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).SetItems; }
        catch (Exception e) { GD.Print($"live: set item data unavailable ({e.Message})"); return null; }
    }

    /// <summary>The own worn items into the reused <see cref="ownSetName"/> (SetNameWatch.Fill; each equip packet and tick runs
    /// this, so nothing is allocated per call).</summary>
    void FillOwnSetName() => ownSetName.Fill(Me.Equips, Me.Outfit2, WornLayer, SetItemIdOf, ServerTime);

    /// <summary>The id a worn item counts under in the set rows: its origin id, else its own (ItemData.OriginOrItemId).</summary>
    internal static int SetItemIdOf(int itemId) => ItemDataOf(itemId)?.OriginOrItemId ?? itemId;

    /// <summary>The new MyPC: a new CEquipment (empty set name), then each worn item's model load marks the set
    /// (FUN_1411ea430, equipmodel.cpp:729) and the refresh runs (FUN_1411ee930).</summary>
    void NewOwnSetName()
    {
        ownSetFxReady = false;
        ownSetName.Reset();
        OwnSetItemsChanged();
    }

    /// <summary>A put on, take off or worn replace: every item that came or went marks the set (FUN_1411ea430 on the new
    /// model's load, FUN_1411ea500 on the old one's detach, equipmodel.cpp:729 / :760), then the refresh runs when marked.
    /// Also the 500 ms tick (<see cref="OwnSetNameTick"/>): an item that expired marks it too (equipment.cpp:3068-3071).</summary>
    void OwnSetItemsChanged()
    {
        if (SetItemTable() is not { } table) return;
        FillOwnSetName();
        if (ownSetName.Commit(table)) PushOwnSetName();
    }

    /// <summary>The 500 ms equipment tick (FUN_1411ebde0 @0x1411ebde0, equipment.cpp:2081-2093) for the own set name.</summary>
    float ownSetNameClock;
    void OwnSetNameTick(float dt)
    {
        if (player == null || !IsInstanceValid(player)) return;   // the tick is the own PC's CEquipment's: only in the field
        ownSetNameClock += dt;
        if (ownSetNameClock < 0.5f) return;
        ownSetNameClock = 0;
        OwnSetItemsChanged();
        // CEquipment::FUN_1411ebde0 (equipment.cpp:2087-2090): detect own codi tab period activation/expiry every 500 ms.
        bool codiNow = WornEquips.OutfitShown(CodiFeature(), Me.CodiStart, Me.CodiEnd, ServerTime);
        if (ownCodiActive is bool prev && prev != codiNow)
        {
            ownCodiActive = codiNow;
            RedressOwn();
            OwnCodiTabActiveChanged?.Invoke(codiNow);
        }
        else if (ownCodiActive == null) ownCodiActive = codiNow;
    }

    /// <summary>FUN_14053f870: the item's data; null when unknown or the item data is missing.</summary>
    internal static Ms2.Ui.Items.ItemData ItemDataOf(int itemId) {
        try { return (itemData ??= SharedItemTable()).Get(itemId); }
        catch (Exception e) { GD.Print($"live: item data unavailable ({e.Message})"); return null; }
    }

    static ItemKinds kinds;
    /// <summary>The extended server dialect's inventory: its tab rule and its instrument and score tabs (the login server's dialect,
    /// <see cref="Ms2.Net.ServerDialects.Current"/>); the stock dialect keeps the stock tabs.</summary>
    public static bool ExtendedTabs => Ms2.Net.ServerDialects.Current == Ms2.Net.ServerDialect.Extended;

    static ItemKinds Kinds() => kinds ??= new ItemKinds(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), SharedItemTable());

    static Ms2.Quest.QuestKinds.Background questKinds;
    static string questKindsDir;

    /// <summary>The quest table columns for QuestBook (questType, repeatable, groupID, guideType), read once per data folder from the quest
    /// XML on a pool thread, started here (entering the game server, behind the loading screen); no lookup when the data is missing.</summary>
    static Func<int, QuestBook.QuestInfoRow?> QuestTable() {
        string dir = Settings.DataDir;
        if (questKinds == null || questKindsDir != dir) {
            questKindsDir = dir;
            // the session's pack set is taken here: PackSet.Shared on the pool thread could replace a newer data folder's set
            Ms2.Formats.Pack.PackSet packs = null;
            Exception missing = null;
            try { packs = Ms2.Formats.Pack.PackSet.Shared(dir); } catch (Exception e) { missing = e; }
            questKinds = new Ms2.Quest.QuestKinds.Background(() => packs != null ? Ms2.Quest.QuestKinds.Load(packs) : throw missing,
                e => GD.Print($"live: quest table unavailable ({e.Message})"));
        }
        var kinds = questKinds;
        return id => kinds.Get(id) is { } r ? new QuestBook.QuestInfoRow(r.Type, r.Repeatable, r.GroupId, r.GuideType) : null;
    }

    /// <summary>
    /// Select the character and migrate to the game server, up to RequestFieldEnter. The chosen character's map becomes the
    /// server's. How it ended (<see cref="EnterResult"/>): a refused start is the LoginToGame answer, a failed connect the
    /// socket error of the game server's connect, a lost login connection its socket error (0 for a clean close).
    /// </summary>
    public async Task<EnterResult> EnterAsync(CharacterEntry chosen)
    {
        Busy = true;
        triggerField = null;
        regionSkills.Clear(); RegionSkillLog.Clear(); ClearFieldEffects(); FieldProperties.Clear();   // a new field: no region skill object or field property survives it
        RandomTargetEffects.Stop(0); randomTargetHost?.Clear(); randomTargetHost = null; RandomTargetEffects.Host = null;
        var from = login;
        try
        {
            if (from == null || from.IsClosed) return Dropped(from, null);
            LoginToGame go;
            short asked = BeginEnterGame();
            gameStartPending = true;   // WorldService::FUN_141bca1e0, the same place in EnterGame (uiserverlistdialog.cpp:634): m_2b8,
            Ms2.Ui.EnterGameReset.Apply(guide, BattleRecords);   // then the guide's saved steps and the individual meter's group (worldservice_1.cpp:798-799)
            var select = GameClient.SelectAsync(from, chosen.User.CharacterId, asked);
            RememberEnterGame(chosen.User.CharacterId, asked);   // EnterGame saves the character, server and channel options right after the request (uiserverlistdialog.cpp:641-649)
            try { go = await select; }
            catch (System.IO.IOException e) when (from.IsClosed) { return Dropped(from, e); }
            if (!go.Ok)
            {
                GD.Print($"live: start refused, result 0x{go.Error:x} '{go.Message}'");
                return new EnterResult(EnterEnd.Refused, go.Error, go);
            }
            leavingLogin = true;   // the login server ends this session now
            NoteServer(GameClient.HostOf(go.Address, host));
            GD.Print($"live: game entry connects to {ShownEndpoint(GameClient.HostOf(go.Address, host), go.Port)}");
            try { (entry, game) = await GameClient.EnterAsync(go, accountId, machine, host, requestGlobalFactor: !Factors.Applied, banWordVersion: BanWords.Version); }
            catch (System.Net.Sockets.SocketException e)
            {
                GD.PushWarning($"live: game connect failed, socket error {(int)e.SocketErrorCode}: {e.Message}");
                HandOverFailed();
                return new EnterResult(EnterEnd.ConnectFailed, (int)e.SocketErrorCode);
            }
            catch (MoveRefusedException e)
            {
                GD.PushWarning("live: enter failed: " + e.Message);
                HandOverFailed();
                return new EnterResult(EnterEnd.MoveRefused, e.Error);
            }
            catch (EntryNoticeException e) when (EntryNoticeBox(e.Notice, e.Gms2, chosen) is Ms2.Ui.Hud.MessageBoxData said)
            {
                GD.PushWarning("live: enter failed: " + e.Message);
                HandOverFailed();
                return new EnterResult(EnterEnd.Notice, e.Notice.Kind, Box: said);
            }
            NoteGameEndpoint(GameClient.HostOf(go.Address, host), go.Port);
            AttachGameReconnect(game);
            Quests.QuestInfo = QuestTable();
            Quests.NextWeekdayStart = (weekday, t) => Ms2.Quest.QuestTime.NextWeekdayStart(weekday, t, MsTime.CalcZoneOffset);
            TrophyData();
            WireQuestRecount();
            ItemReader.SlotOf ??= ItemSlotTable();
            ItemReader.ExtraOf ??= id => { try { return Kinds().ExtraOf(id); } catch (Exception e) { GD.Print($"live: item kinds unavailable ({e.Message})"); return null; } };
            ItemReader.UgcMode ??= () => ProfileImageService.Images.Mode;      // CUgcManager::GetMode, set by UgcSetMode
            ItemReader.Known ??= id => { try { return Kinds().Known(id); } catch { return true; } };   // data unavailable: read every id
            Items.TabOf = id => { try { return Kinds().TabOf(id, ExtendedTabs); } catch { return 7; } };
            ItemReader.NamedUnlisted ??= id => { try { SharedItemTable().NoteFromServer(id); } catch (Exception e) { GD.Print($"live: item data unavailable ({e.Message})"); } };
            Items.Unlisted = ItemReader.Unlisted;
            Items.BaseSlots ??= BaseSlotTable();
            if (Inventory == null) { Inventory = new InventoryView(Items); Inventory.RequestSort = (tab, stack) => Send(new ItemInventorySortRequest((byte) tab, stack)); Inventory.RequestMove = (uid, slot) => Send(new ItemInventoryMoveRequest(uid, slot)); Inventory.RequestEquip = (uid, slot, mode) => Send(new ItemEquipRequest(uid, slot, mode)); Inventory.RequestUnequip = uid => Send(new ItemUnequipRequest(uid)); Inventory.RequestSwapEquip = (uid, slot) => Send(new ItemSwapEquipRequest(uid, slot)); Inventory.RequestEquipGem = (uid, slot) => Send(new GemEquipRequest(uid, slot)); Inventory.RequestUnequipGem = slot => Send(new GemUnequipRequest(slot)); Inventory.RequestUse = (uid, arg) => Send(new ItemUseRequest(uid, arg)); Inventory.RequestDrop = (uid, n) => Send(new ItemInventoryDropRequest(uid, n)); Inventory.RequestDestroy = uid => Send(new ItemInventoryDestroyRequest(uid)); Inventory.RequestExpand = tab => Send(new ItemInventoryExpandRequest((byte) tab)); Inventory.ServerTime = () => GameSession?.ServerTime ?? 0; Inventory.CharacterId = () => CharacterId; Inventory.CanUseItem = CanUseOwnItem; }
            Items.MaxStackOf = id => { try { return Kinds().SlotMax(id); } catch { return uint.MaxValue; } };
            Items.HasCubeTextureMesh = id => { try { return Kinds().HasCubeTextureMesh(id); } catch { return false; } };
            Items.CanUseItem = CanUseOwnItem;
            StartGuide();   // before the early packets: the guide record (0x89) is among them
            // what the server sent before the field enter, in arrival order, through the read loop's handler (no HUD exists yet):
            // the adventure level, quest, item, trophy, title and key table loads among them
            login.Dispose(); login = null;
            this.chosen = chosen;
            TakeEntry();
            return new EnterResult(EnterEnd.Entered);
        }
        catch (Exception ex)
        {
            GD.PushWarning("live: enter failed: " + ex.Message);
            if (leavingLogin) HandOverFailed();   // else no LoginToGame came: the login connection is as it was
            return new EnterResult(EnterEnd.Failed, DisconnectCode(ex));
        }
        finally { Busy = false; }
    }

    /// <summary>The login connection was gone when the start was sent or answered: its socket error, 0 for a clean close.</summary>
    static EnterResult Dropped(TcpTransport t, Exception e)
    {
        int code = Ms2.Ui.FrontEndConnection.CodeOf(t?.Failure ?? e);
        GD.PushWarning($"live: start not sent, the login connection is closed (socket error {code})");
        return new EnterResult(EnterEnd.Dropped, code);
    }

    CharacterEntry chosen;

    /// <summary>The game state's leave ran (<see cref="LeaveGame"/>); the next entry taken (<see cref="TakeEntry"/>) starts a new one.</summary>
    bool gameLeft;

    /// <summary>A game server's entry (the login's, or the next server's after a GameToGame): what it sent before the field
    /// enter, in arrival order, through the read loop's handler, then its RequestFieldEnter becomes the current entry.</summary>
    void TakeEntry()
    {
        gameLeft = false;   // a game state to leave again
        entryNotices.Clear();
        if (entry.Enter != null)
        {
            NoteServerEnter(entry.Enter.Channel); Housing.ServerEnter(); UpdateReconnectIdentity();
            // OnServerEnter (scenestategame.cpp:2127-2135): the maview address, the web api address and the allow-list patterns.
            // STILL-OPEN: the GMS2 form's trailing strings (ServerEnter.Gms2Strings) have no recovered use, so they set nothing.
            Ms2Godot.Ui.WebBrowser.Service.ServerEnter(entry.Enter.Url1, entry.Enter.Url2, entry.Enter.Url3);
        }
        // a new game scene: the old one's OnLeave ran GameEventManagerCli::Clear (scenestategame.cpp:1314)
        InteractShutdowns.Clear();
        Construction.Clear();
        HotTimes.Clear();
        Notices.Clear();
        SaleEvents.Clear();
        BeautySales.Clear();
        EnchantEvents.Clear();
        GuildEvents.GameEventManagerClear();
        MesoRevivals.Clear();
        MasteryReduce.Clear();
        LapenshardUpgradeSales.Clear();
        GameRuleSales.Clear();
        UgcMapSales.Clear();
        TransferItemBound.Clear();
        ExchangeScrollSales.Clear();
        EventFieldPopups.Clear();
        ShutdownItems.Clear();
        SaleItemsRestricted.Clear();
        QuestRewards.Clear();
        LevelUpPackage.Clear();
        BlueMarble.Clear();
        StampEvents.Clear();
        DungeonExtraRewards.Clear();
        DungeonRoomEvents.Clear();
        Attend.Clear();
        MentoringValue.Clear();
        mentoring?.ClearRoles();   // the old session's players are gone (WorldService::FUN_141bbc580)
        CoupleDanceValue.Clear();
        StarShop.Clear();
        UserConditions.Clear();
        ItemBoxes.Clear();
        Snowmen.Clear();
        ItemBuffs.Clear();
        Bingos.Clear();
        FinishPaybacks.Clear();
        MapleSurvivalPassBundle.Clear();
        constructionGuides?.Clear();   // the old scene's guide actors go with no lift effect
        EventStates.Clear();
        Festivals.Clear();
        UgcCommendations.Clear();
        BattlePetSpawns.Clear();
        TimeRuns.Clear();
        CashAttends.Clear();
        BurningLevelups.Clear();
        FieldEffectEvents.Clear();
        GameMenuPopups.Clear();
        SaleHousings.Clear();
        WorldmapEventIcons.Clear();
        CustomTriggerStrings.Clear();
        StringUpdates.Clear();
        Ontime.Clear();
        LongTermAttends.Clear();
        DtRewards.Clear();
        Rps.Clear();
        CollectItemGroups.Clear();
        Galleries.Clear();
        EpicRestarts.Clear();
        ReactorRules.Clear();
        TreeWaterings.Clear();
        TrafficOptimizer.Clear();
        ConstructShowItems.Clear();
        Vip.Reset();
        PcBang.ResetSession();
        CashMarket.Reset();
        // the adventure level, quest, item, trophy, title and key table loads among them
        entry.Replay(Handle, () =>
        {
            AutoEquip.ResetAutoEquip();   // OnServerEnter's FUN_14092f420 (scenestategame.cpp:2070): Unk_Inventory::Clear, inventory.cpp:407
            Furnishing.Clear();           // OnServerEnter's FUN_14092f420 (unit_14092f420_accountsessionstate.cpp:300-301): DAT_143ab2e20 & DAT_143ab2e50
            StoredFurnishing.Clear();
            Me.ClearDungeonExpire();      // the same FUN_14092f420: CMyCharacter::ClearDungeonState (notifydebugstate.cpp:122-129)
            ClearStageAtServerEnter();    // the same FUN_14092f420: CMyCharacter::ClearDungeonState -> ClearStage (notifydebugstate.cpp:121-129)
            Adventure.ServerEnter();
            StubHudData.Instance.Wallet = entry.Enter?.Wallet;
            // the found-taxi list DAT_143ab3078: ServerEnter's second int list (OnServerEnter, scenestategame.cpp:2115-2122);
            // without the enter packet it starts empty, so the stub's offline value never reaches a live session
            taxiCall = null;               // a new server enter drops the call (the state is reset)
            TaxiAction.ServerEnter();      // DAT_143ab3098.RemoveAll() (scenestategame.cpp:2115)
            StubHudData.Instance.FoundTaxis = entry.Enter?.UnlockedTaxis is { } taxis ? new HashSet<int>(taxis) : new HashSet<int>();
            StubHudData.Instance.VisitedFields = entry.Enter?.UnlockedMaps is { } maps ? new HashSet<int>(maps) : new HashSet<int>();   // DAT_143ab3058 (:2108-2114)
            StubHudData.Instance.LoadedFields.Clear();
            Me.Apply(entry.Enter);                 // the exp counters (OnServerEnter, scenestategame.cpp:2085-2086)
            if (entry.Enter is { } enter) Guilds.ServerEnter(enter);   // scenestategame.cpp:2123-2126
        });
        GD.Print($"live: {entry.Early.Count} packets before the field: {Quests.All.Count} quests, {Items.All.Count} items, adventure claimed {Adventure.Claimed.Count}, missions {Adventure.Missions.Count}");
        Ms2.Ui.FieldEnter.Take(fieldEntry, entry.Field, Breakables, Liftables, LiftTargets, Vibrates);   // the login's field: its breakables and lifts wait for its entities
        NewFieldPortals(entry.Field.MapId);
        NewFieldInteractObjects(entry.Field.MapId);
        NewFieldReactors();
        NewFieldMaids();
        syncNumber = entry.Sync?.Number ?? 0;
        var f = entry.Field;
        dungeonRoomId = f.DungeonId;   // OnRequestFieldEnter (FUN_140930ba0): DAT_143ab2884, the entry's as an in-game move's
        if (chosen != null) chosen.User.MapA = f.MapId;
        guide?.QueueOccurrence(GuideOccurrence.FieldId, f.MapId);   // OnRequestFieldEnter after LoadMap (scenestategame.cpp:2353)
        GD.Print($"live: RequestFieldEnter map {f.MapId} pos {f.Position} rot {f.Rotation} portal {f.Portal}");
    }

    /// <summary>The server's arrival (position, rotation, portal) on the move built for the entry's map.</summary>
    public static Travel.Move Decorate(Travel.Move m)
    {
        var f = Instance?.fieldEntry.Current;
        if (m == null || f == null) return m;
        return m with { At = new Vec3(f.Position.X, f.Position.Y, f.Position.Z), RotZDeg = f.Rotation.Z, EntryPortal = f.Portal };
    }

    Field triggerField;                                  // the field the Trigger packets apply to
    /// <summary>Whether this connection's mesh trigger records carry the original's animation flag; its fields read it.</summary>
    public readonly TriggerMeshFlags MeshFlags = new();
    readonly List<byte[]> pendingTriggers = new();       // Trigger packets that came before the field was built
    /// <summary>WorldService m_848: the field's trigger effect nifs by object id (Trigger types 0x10-0x12).</summary>
    public readonly Ms2.Ui.FieldEffectNifs EffectNifs = new();
    /// <summary>WorldService m_aa0: CRandomTargetEffectController (Trigger types 0x17-0x19, worldservice_1.cpp:8894-8924).</summary>
    public readonly Ms2.Ui.RandomTargetEffectController RandomTargetEffects = new();
    RandomTargetEffectHost randomTargetHost;

    /// <summary>PC::vfunc_23 (pc.cpp:4633-4660) for the own pc, past the body and its item effects: the tail loop
    /// (pc.cpp:4647-4653) and m_spRandomTarget12c8's Hide/Show (CRandomTargetEffect, randomtargeteffect.cpp:222-240).</summary>
    void OwnBodyShown(bool on)
    {
        ownTails?.Set.SetVisible(on);
        RandomTargetShown(selfObject, on);
    }

    /// <summary>PC::vfunc_23's m_spRandomTarget12c8 Hide/Show (pc.cpp:4654-4660): the pc's random target effect, when
    /// it has one, hides with the body. The controller's next toggle shows it again (CRandomTargetEffectController::Update),
    /// as in the client.</summary>
    public void RandomTargetShown(int objectId, bool on) => randomTargetHost?.SetVisible(objectId, on);

    /// <summary>PC::vfunc_42's m_spRandomTarget12c8 SetScale (pc.cpp:4569-4570): the factor kept for the pc's next random
    /// target effect (<see cref="RandomTargetEffectHost.SetAlpha"/>).</summary>
    public void RandomTargetAlpha(int objectId, float alpha) => randomTargetHost?.SetAlpha(objectId, alpha);

    /// <summary>~PC drops the pc's m_spRandomTarget12c8 (<see cref="RandomTargetEffectHost.Remove"/>).</summary>
    public void RandomTargetPcGone(int objectId) => randomTargetHost?.Remove(objectId);

    /// <summary>The rest of PC::vfunc_42 on the own pc after its tree (pc.cpp:4564-4570): the tails and the random target.</summary>
    void OwnPartsAlpha(float alpha)
    {
        ownTails?.Set.SetAlpha(alpha);
        RandomTargetAlpha(selfObject, alpha);
    }

    /// <summary>
    /// Trigger (RecvOp 0x4E): CSceneStateGame::OnTrigger (@0x141721270, scenestategame.cpp:3653) hands it to
    /// CTriggerService::FUN_141861840; the object events of types 2 and 3 go to the field's trigger objects
    /// (World.FieldTriggers). A packet before the field is built waits for it. The guide type (9) goes to the guide event
    /// pane at once (Ms2.Ui.Guide.TriggerGuide), as it needs no field.
    /// </summary>
    void OnTrigger(byte[] body)
    {
        if (LogPackets) GD.Print($"live: Trigger in {Convert.ToHexString(body, 0, Math.Min(body.Length, 24))}{(body.Length > 24 ? ".." : "")}");
        if (Ms2.Ui.Guide.TriggerGuide.Apply(body, game.Profile, GuidePane, Movie, guide,
                z => { if (player != null && IsInstanceValid(player)) player.TurnToRotZ(z); },
                c => TriggerNotApplied(TriggerObjects.Ui, c.Sub),   // every sub of CTriggerService::FUN_1418627c0 (triggerservice.cpp:633) is handled; only another sub gets here
                player != null && IsInstanceValid(player) ? player.EnterTriggerEmotion : null, TriggerFace,
                z => { if (player != null && IsInstanceValid(player)) player.FaceRotZ(z); },
                (pt, immediate) => { if (player != null && IsInstanceValid(player)) player.LookAtPointMs2(pt, immediate); },
                TypingGameReceived)) return;
        if (ReadUiTrigger(body)) return;
        if (EffectNifs.ApplyTrigger(body, game.Profile)) return;     // types 0x10-0x12: WorldService m_848 and the npcs' Eff_UI nifs
        if (body.Length > 0 && TriggerObjects.ClientType(body[0], game.Profile) is var ct && (TriggerObjects.NotPorted(ct) || TriggerObjects.ClientIgnores(ct)))
        {
            if (TriggerObjects.NotPorted(ct)) TriggerNotApplied(ct, 0);     // the client applies it; this port does not (logged once)
            return;                                                          // a type without a client case does nothing
        }
        MeshFlags.From(game.Session?.Offered ?? default);
        if (triggerField != null && GodotObject.IsInstanceValid(triggerField) && triggerField.Triggers != null) ApplyTrigger(triggerField, body, game.Profile);
        else pendingTriggers.Add(body);
    }

    /// <summary>OnCameraInterpolation (@0x14173a5b0, scenestategame.cpp:4061-4064): the trigger service's camera reset on the
    /// field's camera (<see cref="World.FieldTriggers.ResetCamera"/>).</summary>
    void OnCameraInterpolation(CameraInterpolation m)
    {
        bool on = triggerField != null && GodotObject.IsInstanceValid(triggerField) && triggerField.Triggers != null;
        if (on) triggerField.ResetTriggerCamera(m.Seconds);
        if (LiveCheck) GD.Print($"live: camera reset over {m.Seconds:0.##} s{(on ? "" : " (no field yet, nothing to reset)")}");
    }

    /// <summary>Field property 7's apply or unapply (FieldPropertyWeatherCli, fieldpropertycli.cpp:197-199;
    /// CEffectService::FUN_1411a7e80, effectservice.cpp:1934-1966): swaps the field's weather sky object.</summary>
    void OnWeatherPropertyChanged(byte weather)
    {
        if (triggerField != null && GodotObject.IsInstanceValid(triggerField))
            triggerField.ApplyWeatherProperty(weather);
    }

    /// <summary>Field property 10's apply or unapply (CameraMgr::FUN_140aeb900): the field's local cameras on or off. Before the
    /// field is built there is no camera yet; <see cref="OnFieldBuilt"/> gives it the value then.</summary>
    void OnLocalCamerasChanged(bool on)
    {
        var cam = triggerField != null && GodotObject.IsInstanceValid(triggerField) ? triggerField.TriggerCamera : null;
        if (cam != null) cam.LocalCamerasOn = on;
        if (LiveCheck) GD.Print($"live: local cameras {(on ? "on" : "off")}{(cam == null ? " (no field yet)" : $", mode {cam.ModeType}")}");
    }

    /// <summary>OnLocalCamera (@0x14173a370, scenestategame.cpp:6580-6588): CameraMgr::FUN_140aecbb0 on the field's camera
    /// (<see cref="World.TriggerCamera.EnterLocal"/>); before the field is built there are no setups, so nothing happens.</summary>
    void OnLocalCamera(LocalCamera m)
    {
        var cam = triggerField != null && GodotObject.IsInstanceValid(triggerField) ? triggerField.TriggerCamera : null;
        bool found = cam != null && cam.EnterLocal(m.Id, m.ObjectId, m.Enter);
        if (LiveCheck)
            GD.Print($"live: local camera {m.Id} {(m.Enter ? "enter" : "leave")} object {m.ObjectId}: " +
                     (cam == null ? "no field yet" : !found ? $"no setup ({cam.Setups.Count} on the field)" : $"mode {cam.ModeType}"));
    }

    /// <summary>
    /// OnPremiumClub (scenestategame.cpp:8426): mode 0 sets the premium end time of the player it names (own or shown), which the item use
    /// checks (PC::IsVip), and refreshes the inventory buttons. Non-zero modes feed <see cref="Vip"/> (UIVIPDialog / UIVIPGoodsShopDialog).
    /// </summary>
    void OnPremiumClub(Ms2.Net.Packets.PremiumClub m)
    {
        if (m.Kind != Ms2.Net.Packets.PremiumClubKind.Time)
        {
            if (!HandlePremiumClubDialog(m)) ReadNotApplied("PremiumClub", m.Mode);   // OnPremiumClub (scenestategame.cpp:8425) forwards it to UIVIPDialog::FUN_140fb87d0 (uivipdialog.cpp:234), which has cases for modes 1 and 2 only
            return;
        }
        if (!m.HasPlayerId) { ReadNotApplied("PremiumClub", m.Mode); return; }   // the 9-byte form: only the login session sends it (after the character list), never the game session
        if (m.PlayerId == selfObject)
        {
            Me.PremiumTime = m.EndTime; RedressOwn();   // FUN_141662d60 (pc.cpp:2198): the VIP items tagged again
            QuickSlotGrayDirty?.Invoke();               // :8437-8438 MyPC::vfunc_108 -> FUN_1419f37f0(1): the quick slots' gray state (VIP items)
        }
        else if (remote == null || !remote.SetPremiumTime(m.PlayerId, m.EndTime)) return;   // WorldService::FindPCById found no player: the client returns
        // :8436 FUN_141a60f00 (uinametag.cpp:694) re-sets the PC's name tag; its data (FUN_141a5ff60) and symbol (CNametagSymbolTable::GetIcon,
        // FUN_141663080 reads the TENCENTVIP grade) read no premium time, so nothing to redraw: not ported
        InventoryButtonsDirty?.Invoke();   // :8439-8441 the inventory dialog (0x4e2d)'s UpdateButtonState (bOpenBank reads IsVip)
    }

    /// <summary>WeddingManager's proxy state (m_proxy.m_nState), what WeddingManager::IsInProgress reads (the item requirements).</summary>
    public readonly Ms2.Ui.Hud.WeddingManagerState Wedding = new();
    bool? weddingFeature;
    bool WeddingFeature()
    {
        if (weddingFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.Hud.WeddingManagerState.Feature - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        weddingFeature = on;
        return on;
    }

    /// <summary>WeddingManager::OnPacket (weddingmanager.cpp:198-235): read only with feature 0x104; handles all 22 client modes
    /// (<see cref="Ms2.Ui.Hud.WeddingManagerState.OnPacket"/>); any mode outside the client's switch is logged once.</summary>
    void OnWeddingPacket(Ms2.Net.Wire.RawPacket p)
    {
        if (!WeddingFeature()) return;
        var m = Ms2.Net.Packets.WeddingPacket.Read(p.Reader());
        if (!Wedding.OnPacket(m)) ReadNotApplied("Wedding", m.Mode);   // WeddingManager::OnPacket (@0x141b83750, weddingmanager.cpp:198-235) handles all 22 modes and has no default
    }

    readonly HashSet<(string, int)> packetsNotApplied = new();

    /// <summary>The opcodes no branch of <see cref="Handle"/> took, when set (null in the game: the headless trigger sweep,
    /// tests/TriggerSweepCheck.cs, sets it to see which server packets this port drops).</summary>
    internal HashSet<ushort> UnhandledOpcodes;

    /// <summary>A packet read whole but not applied (its client state has no home here yet): logged once per packet name and mode.</summary>
    void ReadNotApplied(string name, int mode)
    {
        if (packetsNotApplied.Add((name, mode))) GD.Print($"live: {name} mode {mode} read, not applied");
    }

    readonly HashSet<int> triggersNotApplied = new();

    /// <summary>The trigger's Ui sub 9 (FUN_1418641e0, triggerservice.cpp:1052-1068): the face emotion of the object of that id
    /// (WorldService::FUN_141bd1200, worldservice_1.cpp:6153: any field object cast to PCBase): the own pc's, another player's
    /// (<see cref="RemoteLayer.TriggerUserFace"/>) or an npc's (<see cref="NpcLayer.TriggerFace"/>); no object of the id does
    /// nothing (the client returns, :1057-1058).</summary>
    void TriggerFace(int objectId, string name)
    {
        if (objectId == selfObject && player != null && IsInstanceValid(player)) player.TriggerFace(name);
        else if (remote != null && remote.TriggerUserFace(objectId, name)) { if (LiveCheck) GD.Print($"live: trigger face pc {objectId} '{name}' now '{remote.UserFace(objectId)?.Current ?? "no face"}'"); }
        else if (remote != null && remote.TriggerNpcFace(objectId, name)) { if (LiveCheck) { GD.Print($"live: trigger face npc {objectId} '{name}'"); NpcFaceProbe(objectId, name); } }
        else if (LiveCheck) GD.Print($"live: trigger face {objectId} '{name}': no object of the id");
    }

    /// <summary>Live check only: waits out the npc's texture wait, logs the frame the face shows and the mesh it is on, and with
    /// MS2_LIVE_CHAT_SHOTS saves the screen and a 3x crop around that mesh (npcface_&lt;object&gt;_&lt;name&gt;[_crop].png).</summary>
    async void NpcFaceProbe(int objectId, string name)
    {
        try
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            Ms2.Ui.FaceEmotion fe = null;
            await LiveWait.Until(tree, () =>
            {
                fe = remote?.NpcFace(objectId);
                return fe == null || fe.Current != name || fe.Frame >= 0;
            }, 600);
            if (fe == null || name.Length == 0) return;
            string target = fe.Group?.Find(name)?.Texture?.Target;
            var body = remote?.NpcBody(objectId);
            var mesh = target == null || body == null ? null : body.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .FirstOrDefault(m => m.Visible && (m.Name.ToString() == target || m.Name.ToString() == target.Replace(':', '_')));
            var cam = tree.Root.GetCamera3D();
            Vector2? at = null;
            if (mesh != null && cam != null)
            {
                var c = mesh.GlobalTransform * mesh.GetAabb().GetCenter();
                if (!cam.IsPositionBehind(c)) at = cam.UnprojectPosition(c);
            }
            GD.Print($"live: npc face {objectId} '{name}' now '{fe.Current}' frame {fe.Frame} on {mesh?.Name.ToString() ?? "no mesh"} ({target ?? "no texture"}), screen {at?.ToString() ?? "-"}");
            string dir = TestHooks.Env(Hook.LIVE_CHAT_SHOTS);
            if (string.IsNullOrEmpty(dir)) return;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var img = tree.Root.GetTexture().GetImage();
            DirAccess.MakeDirRecursiveAbsolute(dir);
            img.SavePng(System.IO.Path.Combine(dir, $"npcface_{objectId}_{name}.png"));
            if (at is { } p)
            {
                const int half = 80;
                int x = Mathf.Clamp((int)p.X - half, 0, Mathf.Max(0, img.GetWidth() - 2 * half)), y = Mathf.Clamp((int)p.Y - half, 0, Mathf.Max(0, img.GetHeight() - 2 * half));
                var crop = img.GetRegion(new Rect2I(x, y, Mathf.Min(2 * half, img.GetWidth()), Mathf.Min(2 * half, img.GetHeight())));
                crop.Resize(crop.GetWidth() * 3, crop.GetHeight() * 3, Image.Interpolation.Nearest);
                crop.SavePng(System.IO.Path.Combine(dir, $"npcface_{objectId}_{name}_crop.png"));
            }
        }
        catch (System.Exception e) { GD.Print($"live: npc face {objectId} '{name}' probe failed: {e.Message}"); }
    }

    /// <summary>A UI trigger command read but not applied: logged once per type and sub.</summary>
    void TriggerNotApplied(byte type, byte sub)
    {
        if (triggersNotApplied.Add(type << 8 | sub)) GD.Print($"live: Trigger type 0x{type:x} sub {sub} read, not applied");
    }

    /// <summary>
    /// The Trigger UI types, read whole (CTriggerService::FUN_141861840, triggerservice.cpp:366):
    /// Dialog 0xf (0x4e99/0x4e9a, 0x4ed3; kind 1's timer 0x4e95 and kinds 2/5's PvP observer 0x4e96 go to the HUD), the side popup talk 0x13
    /// (UISidePopupTalk 0x4f57, the HUD's when it listens), the set-visible list 0x14 (FindObjectByName, the object's state) and the npc duel bar
    /// 0x15 (UINpcDuelHPBarDialog 0x4f62, the HUD's when it listens). Kind 4 opens the timer and the team PvP score dialog 0x4ed3 (the HUD's when it listens).
    /// STILL-OPEN: Dialog kind 3 (CTriggerService::FUN_141862110 @0x141862110, triggerservice.cpp:600-615: the timer, then dialogs 0x4e99 and 0x4e9a
    /// open for a duration over 0, else close). No retail recording has it and the Maple2 server never sends it, so only its timer is set
    /// and it is logged once; each other unhandled type and kind is logged once too.
    /// </summary>
    bool ReadUiTrigger(byte[] body)
    {
        if (body.Length < 1) return false;
        var r = new Maple2.PacketLib.Tools.ByteReader(body);
        byte type = TriggerObjects.ClientType(r.ReadByte(), game.Profile);
        try
        {
            switch (type)
            {
                case TriggerObjects.TargetLookCenterCamera:
                {
                    var lc = TriggerObjects.ReadLookCenterCamera(r);
                    var cam = triggerField != null && GodotObject.IsInstanceValid(triggerField) ? triggerField.TriggerCamera : null;
                    cam?.ApplyLookCenter(lc, (uint)Time.GetTicksMsec());
                    return true;
                }
                case TriggerObjects.Dialog:
                {
                    var d = TriggerObjects.ReadDialog(r, GameProfile);
                    if (d.Kind is >= TriggerDialogCommand.Timer and <= TriggerDialogCommand.PvpDuel) FieldTimer.Set(d.Start, d.Duration, d.AutoRemove);   // WorldService::FUN_141bc6f60, every kind 1-5
                    if (d.Kind == TriggerDialogCommand.Timer) TriggerTimerReceived?.Invoke(d);
                    else if (d.Kind is TriggerDialogCommand.PvpObserver or TriggerDialogCommand.PvpDuel && PvpObserverReceived != null) PvpObserverReceived(d);
                    else if (d.Kind == TriggerDialogCommand.PvpTeam && PvpTeamTimerReceived != null) PvpTeamTimerReceived(d);
                    else TriggerNotApplied(type, d.Kind);   // kind 3 (triggerservice.cpp:600, dialogs 0x4e99/0x4e9a): no server sends it, see the summary
                    return true;
                }
                case TriggerObjects.SidePopup:
                {
                    var popup = TriggerObjects.ReadSidePopup(r);
                    if (SidePopupReceived != null) SidePopupReceived(popup); else TriggerNotApplied(type, popup.Kind);
                    return true;
                }
                case TriggerObjects.SetVisibleUi:
                {
                    var v = TriggerObjects.ReadSetVisibleUi(r);
                    if (SetVisibleUiOf is { } apply)
                    {
                        var found = apply(v.State, v.Names);
                        GD.Print($"live: set visible ui {v.State} '{v.Names}' -> {(found == null || found.Count == 0 ? "no object" : string.Join(",", found))}");
                    }
                    else TriggerNotApplied(type, v.State);
                    return true;
                }
                case TriggerObjects.TextPopup:
                {
                    string xml = TriggerObjects.ReadTextPopup(r);
                    TriggerScriptReceived?.Invoke(xml);
                    return true;
                }
                case TriggerObjects.BoxResult:
                {
                    int res = TriggerObjects.ReadBoxResult(r);
                    TriggerBoxResultReceived?.Invoke(res);
                    return true;
                }
                case TriggerObjects.DuelHpBar: { var bar = TriggerObjects.ReadDuelHpBar(r); if (DuelHpBarReceived != null) DuelHpBarReceived(bar); else TriggerNotApplied(type, bar.Show ? (byte)1 : (byte)0); return true; }
                case TriggerObjects.RandomTargetSequence:
                case TriggerObjects.RandomTargetFlicker:
                case TriggerObjects.RandomTarget3:
                {
                    var rt = TriggerObjects.ReadRandomTargetEffect(type, r);
                    RandomTargetEffects.Apply(rt, (uint)Time.GetTicksMsec());
                    return true;
                }
                default: return false;
            }
        }
        catch (Exception e) { GD.PushWarning($"live: Trigger type 0x{type:x}: {e.Message}"); return true; }
    }

    /// <summary>The object events the trigger packets applied so far (the live harness's trigger step reads it).</summary>
    internal static int TriggerEventsApplied;

    static void ApplyTrigger(Field field, byte[] body, ProtocolProfile profile)
    {
        if (field.Triggers == null) return;
        int n = field.Triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(body), profile);
        TriggerEventsApplied += n;
        if (n > 0 && LiveCheck) GD.Print($"live: Trigger applied {n} object event(s)");
    }

    /// <summary>A node's position in the client's z-up coordinates (the inverse of the field's G); null without a live node.</summary>
    static System.Numerics.Vector3? ClientPositionOf(Node3D n) =>
        n != null && IsInstanceValid(n) && n.IsInsideTree() ? new System.Numerics.Vector3(n.GlobalPosition.X, -n.GlobalPosition.Z, n.GlobalPosition.Y) : null;

    /// <summary>CDropItem::CanStackIntoInventory (@0x1411906a0, dropitem.cpp): a bag stack of the item's id with room for the drop's amount.</summary>
    bool DropCanStack(FieldAddItem d)
    {
        if (Items == null || d.Item == null) return false;
        uint max = Items.MaxStackOf?.Invoke(d.ItemId) ?? 1u;
        if (max <= 1) return false;
        foreach (var have in Items.All)
            if (have.Id == d.ItemId && (long)max >= (long)have.Amount + d.Amount) return true;
        return false;
    }

    /// <summary>StateUseFurniture's <c>firstPCBone</c> lookup (stateusefurnituredata.cpp:230-241) for the own and remote PCs:
    /// the furniture cube as the field's cube layer draws it (<see cref="World.FieldCubes.FurnitureBone"/>).</summary>
    UseFurnitureState.BoneFind FurnitureBoneOf(string key, string bone, out System.Numerics.Vector3 position, out System.Numerics.Matrix4x4 rotation)
    {
        if (triggerField != null && IsInstanceValid(triggerField) && triggerField.PlacedCubes is { } cubes) return cubes.FurnitureBone(key, bone, out position, out rotation);
        position = default;
        rotation = System.Numerics.Matrix4x4.Identity;
        return UseFurnitureState.BoneFind.NoNode;
    }

    /// <summary>StateUseFurniture::vfunc_3's sync source (stateusefurnituredata.cpp:212-229): the furniture cube's active
    /// sequence time as the field's cube layer plays it (<see cref="World.FieldCubes.FurnitureSequenceTime"/>).</summary>
    bool FurnitureSequenceTimeOf(string key, out double seconds)
    {
        seconds = 0;
        return triggerField != null && IsInstanceValid(triggerField) && triggerField.PlacedCubes is { } cubes && cubes.FurnitureSequenceTime(key, out seconds);
    }

    (Field Field, Action Do) leavesTree;   // what the last built field's TreeExiting does here

    /// <summary>One handler for each field, the last one: a field that stayed for another channel is built again, and the old channel's
    /// layers are gone by then.</summary>
    void WhenLeavesTree(Field field, Action act)
    {
        if (leavesTree.Field == field) field.TreeExiting -= leavesTree.Do;
        leavesTree = (field, act);
        field.TreeExiting += act;
    }

    void OnFieldBuilt(Field field, ModelBuilder builder)
    {
        if (entry == null || game == null) return;   // a field with no game connection (the login and select scenes) has no game layers
        var built = new HashSet<Node>(field.GetChildren());   // perf-ok: once per field build
        triggerField = field;
        ClearGuideCamera();
        fieldBuilder = builder;
        field.InCubeMode = () => CubeCraft.InCubeMode;   // WorldService::GetPlayerHeight's PC::IsInCubeMode
        FieldProperties.Lights = field;   // the field's ambient and sun light entities: stored light records apply now
        if (field.TriggerCamera != null) field.TriggerCamera.LocalCamerasOn = FieldProperties.LocalCamerasOn;   // CameraMgr m_24c is not the field's: the list's kind 10 may have come first
        field.ApplyAreaEffect(FieldEffectEvents.AreaEffect(FieldId ?? 0, field.MapEffectId));   // CEffectService::vfunc_1: a held field effect event dresses the field
        if (FieldProperties.Weather != 0) field.ApplyWeatherProperty(FieldProperties.Weather);   // FieldPropertyWeatherCli: stored weather applies now
        if (field.Triggers != null) field.Triggers.EndNpcTalk = EndTalkMode0;   // TriggerObjectCamera::vfunc_3 mode 4 (triggeractioncli.cpp:946-947)
        FieldProperties.Scene = field;    // its MS2PhysXScene: a stored gravity record applies now
        // the states that came before the build: the actors land on them (FieldTriggers.Restoring)
        if (field.Triggers != null) field.Triggers.Restoring = true;
        try { foreach (var body in pendingTriggers) ApplyTrigger(field, body, game.Profile); }
        finally { if (field.Triggers != null) field.Triggers.Restoring = false; }
        pendingTriggers.Clear();
        if (pendingBackground != null) { ShowBackground(field, pendingBackground); pendingBackground = null; }
        if (pendingHomeSetting is { } home) { pendingHomeSetting = null; ApplyHomeSetting(home.Bg, home.Light, home.Camera); }
        regionSkills.Clear(); RegionSkillLog.Clear();
        HitEffects.Clear();
        PcHud.Clear();
        if (LiveCheck) PcHud.Changed ??= (id, s) => GD.Print($"live: pc hud {id}: state 0x3f {s.StateHidden}, hidden {s.Hidden}, dead {s.Dead} -> parts {(s.HidesPart ? "hidden" : "shown")}");
        var layer = remote = new RemoteLayer(field, builder, entry.Enter.CharacterId) { Hud = PcHud, Feature8e = CodiFeature, ServerNow = () => ServerTime, HotTimes = HotTimes, ItemExists = id => ItemExists?.Invoke(id) ?? true, HitEffects = HitEffects, SightRange = () => FieldProperties.SightRange, SightBand = () => FieldProperties.SightBand, OwnStateId = () => player?.ClientStateId ?? 0, OwnGroundDistance = () => player?.GroundDistance ?? 0f, FieldBoundsMaxZ = () => player?.BoundsMax.Z ?? float.MaxValue, FieldWorldBox = () => player != null ? (player.BoundsMin, player.BoundsMax) : null, NpcTalking = () => IsTalking(), OwnPosition = () => ClientPositionOf(player), PortalSummonTarget = PortalSummonTargetPosition, FurnitureBone = FurnitureBoneOf, FurnitureCubeTime = FurnitureSequenceTimeOf };
        field.CameraNpcs = remote.CameraNpcs;   // the npcs that pull the camera back
        remote.Tracker.Profile = game.Profile;
        remote.Tracker.Entered(entry.Enter.ObjectId);   // the ServerEnter the entry took: the own damage records' owner
        remote.BounceEffectShutdown = () => Ms2.Ui.Hud.DamageHitEffects.WithoutThrottle(ContentShutdown.IsShutdown(0x73), layer.Gms2Data);
        remote.Optimizer.FieldShowHitEffect = CurrentFieldData()?.ShowHitEffect ?? true;   // COptimizer::FUN_141c1ca80 at the load
        // WorldService::FUN_141bd1200 finds MyPC too: other players' StateHold on the own mount reads its seats
        remote.SelfPc = id => id == selfObject && player != null && IsInstanceValid(player) ? player : null;
        remote.SelfPassengers = OwnPassengers;
        // the sight band's and the bushes' own pc (MyPC in m_0e8, UpdateZoneFading's first test): SetAlpha(a, false)
        remote.OwnPlayer = () => player != null && IsInstanceValid(player) ? player : null;
        remote.OwnBuffAlpha = () => OwnBuffList?.ComputeAlphaBlending() ?? 1f;
        remote.OwnSetAlpha = a => { if (player != null && IsInstanceValid(player)) NodeFade.Set(player.Visual, a, false); OwnPartsAlpha(a); };
        BindPets(remote);
        remote.Numbered = (n, npc, pc) => DamageNumbered?.Invoke(n, npc, pc);
        remote.BindLocalCamera(field);
        if (FieldCubeCells() is { } cubeCells) { BindHomemadeLoopSounds(cubeCells.Functions); cubeCells.Functions.Sounds = new CubeStateSounds(this, remote); }   // vfunc_11's state + homemade loop sounds
        RandomTargetEffects.Stop(0);   // WorldService::LoadMap (worldservice_1.cpp:3324): new CRandomTargetEffectController on every map load
        randomTargetHost?.Clear();
        randomTargetHost = new RandomTargetEffectHost(
            id => id == selfObject && player != null && IsInstanceValid(player) ? player : remote?.NodeOfTaken(id),
            SpawnKeptEffect, StopKeptEffect);
        RandomTargetEffects.Host = randomTargetHost;
        expOrbs = BuildExpOrbs(field);
        remote.NpcExpShown = (npc, exp) => { StartExpOrb(npc, exp); NpcExpShown?.Invoke(npc, exp); };
        remote.NpcAdded = npc => NpcAdded?.Invoke(npc);
        remote.NpcRemoved = OnNpcRemoved;
        remote.UseEffectNifs(EffectNifs);
        remote.RegionSkillOf = id => regionSkills.TryGetValue(id, out var s) ? s : null;
        remote.RegionSkillRemoved = id => regionSkills.Remove(id);
        remote.PvpPcLeft = id => PvpManager.Teams.MarkOffline(id);
        remote.Viewer = () => player != null && IsInstanceValid(player) ? player.GlobalPosition : null;
        remote.BattleStanceChanged = (id, on) => BattleStanceChanged?.Invoke(id, on);
        remote.TargetBarOf = () => TargetBar;
        remote.DuelBarOf = () => DuelBar;
        remote.KillCountOf = () => KillCount;
        remote.OwnDamaged = () => OwnDamaged?.Invoke();
        remote.OwnLevel = () => Me.User?.Level ?? 0;
        remote.PcShown += pc => FieldPcShown?.Invoke(pc);
        remote.PcLeft += id => FieldPcLeft?.Invoke(id);
        remote.PcDestroyed += name => FieldPcDestroyed?.Invoke(name);
        remote.PvpPcHpChanged += (id, hp, max) => FieldPvpHpChanged?.Invoke(id, hp, max);
        EnsureFittingDollResolver();
        fittingDollLayer = new FittingDollLayer(field, builder, FittingDolls);
        var kinds = Kinds();
        // CItem::GetIconPath of the dropped record, for the model and the pickup text (dropitem.cpp:386-414, :693)
        Func<Ms2.Ui.GameTables> iconTables = () => Ms2.Ui.GameTables.Shared(field.Packs, GameOptions.StringLanguage);
        Func<FieldAddItem, string> dropIcon = d => Ms2.Ui.Items.DropIcon.PathOf(d, iconTables, kinds.IconPath);
        var dropLayer = drops = new DropLayer(field, builder, entry.Enter.CharacterId, kinds.Shown,
            id => kinds.ExtraOf(id) is { } x && x.HasFlag(ItemExtra.Pet), dropIcon);
        dropLayer.Send = Send;
        dropLayer.Reached = (item, picker, meso) =>
        {
            // the picker must be a PC (kind 0x6200004)
            Ui.DamageTarget pc = picker == selfObject ? null : remote?.DamageOf(picker);
            if (picker != selfObject && pc == null) return;
            if (item.IsMeso) MesoGained?.Invoke(pc, meso);
            else if (kinds.TypeOf(item.ItemId) == 3) ItemGained?.Invoke(pc, item.Amount, dropIcon(item));
        };
        // IsActionKeyDown: the held key, read through Unk_PCMove::FUN_141683ef0's gate (unit_141682f80.cpp:496-517)
        dropLayer.GetKeyDown = () => PickupKeyHeld && !Ms2.Ui.InputBlock.OwnKeysBlocked;
        dropLayer.PickupBlocked = () => !DropPickup.PickupAllowed(Me.Dead, player != null && IsInstanceValid(player) && player.Mount is { } ride && ride.Data.DisablePickUp);
        dropLayer.PlayerPosition = () => ClientPositionOf(player);
        // FindObjectById: a player, or a pet or npc (the own pet's pick makes it the drop's fly-to target, dropitem.cpp:650)
        dropLayer.ActorPosition = id => id == selfObject ? ClientPositionOf(player) : remote?.PositionOf(id) ?? remote?.NpcPositionOf(id);
        dropLayer.OwnPet = OwnPetForPick;
        dropLayer.OwnPetLoot = () => Pets.Loot;
        dropLayer.PetRequested = (d, pet) =>
        {
            if (LogPackets) GD.Print($"live: drop pet request {d.ObjectId} item {d.ItemId} pet {pet}");
            DropPetRequest?.Invoke(d.ObjectId, pet);
        };
        dropLayer.TabOf = id => Inventory?.TabOfItem(id) ?? 7;
        dropLayer.HasEmptyCell = tab => Inventory?.HasEmptyCell(tab) ?? true;
        dropLayer.CanStack = DropCanStack;
        dropLayer.Effects = () => FieldEffects;
        dropLayer.OwnerNpc = id => remote?.NpcRowOf(id);
        dropLayer.FieldId = () => FieldId ?? 0;
        dropLayer.InteractAt = at => InteractObjects?.FindNearest(new Ms2.Formats.Model.Vec3(at.X, at.Y, at.Z), skipDisabled: false)?.Row;
        dropLayer.PcForward = id =>
        {
            float? rotZ = id == selfObject ? player != null && IsInstanceValid(player) ? player.FacingRotZ : null : remote?.UserRotZ(id);
            if (rotZ is not { } z) return null;
            Ms2.Ui.Skills.SkillHit.Axes(z, out var forward, out _);
            return forward;
        };
        dropLayer.CharacterPosition = id => id == entry.Enter.CharacterId ? ClientPositionOf(player) : PcClientPositionOfCharacter(id);
        dropLayer.NpcBoxCentre = id => remote?.NpcBoxCentre(id);
        dropLayer.ObjectKind = id => remote?.ObjectKind(id, selfObject) ?? (id == selfObject && selfObject != 0 ? 1 : 0);
        dropLayer.Sound = (path, kind, at) =>
        {
            if (LogPackets) GD.Print($"live: drop sound {path} kind {kind}");
            FieldAudio.Instance?.PlaySoundEvent(path, kind, new Vector3(at.X, at.Z, -at.Y), player != null && IsInstanceValid(player) ? player.GlobalPosition : null);
        };
        dropLayer.SelfObjectId = () => selfObject;
        dropLayer.PickedByMe = DropPickedByMe;
        // the character's block, asked for each time: a settings import reads the character's file again into a new object
        dropLayer.AutoLoot = static () => GameOptions.AutoLoot;
        dropLayer.ItemType = kinds.TypeOf;
        dropLayer.AutoRequested = d =>
        {
            if (LogPackets) GD.Print($"live: drop auto request {d.ObjectId} item {d.ItemId} kind 0x{d.DropKind:x}");
            DropAutoRequest?.Invoke(d.ObjectId);
        };
        dropLayer.SurvivalField = () => GlobalSurvivalKind != 0;
        dropLayer.Level = () => player != null && IsInstanceValid(player) && Me.User is { } u ? u.Level : null;
        dropLayer.ActionBlocked = a => Blocks.FindBlockedAction(a) != null;
        dropLayer.BlockedText = a => Blocks.BlockedMessage(a, 0x20);
        dropLayer.ChatLine = text => Blocks.Notice?.Invoke(text);                  // FUN_1412751b0(text, 0x14): the HUD's chat line
        dropLayer.Notice = id =>
        {
            string text = Ms2.Ui.Hud.MessageBoxData.Common(id);
            if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
            if (LogPackets) GD.Print($"live: drop notice 0x{id:x}");
            DropNotice?.Invoke(id);
        };
        dropLayer.SystemSound = key =>
        {
            bool played = FieldAudio.Instance?.PlayUi(key) == true;
            if (LogPackets) GD.Print($"live: drop system sound {key}: {(played ? "played" : "not played")}");
            DropSystemSound?.Invoke(key, played);
        };
        // the field is freed: its tracker stops filling Events (a newer field's layer is left alone); the guide stops and
        // updates on the map's unload (worldservice_1.cpp:10021)
        // the field's effects go with it: the own buffs' keep effect ids are forgotten, kept anew in the next field; the own
        // removes still queued play their held stop effects first, in this field (its effect ids are its own)
        WhenLeavesTree(field, () =>
        {
            if (drops == dropLayer) { drops = null; PickupKeyHeld = false; }
            OnFieldTreeExiting(layer);
        });
        AddReactorLayer(field, builder);
        // the field is whole: the entry's answer (the login's comes through the flow as well; only one goes out)
        field.Loaded -= FieldLoaded;   // a field that stayed for another channel has it already
        field.Loaded += FieldLoaded;
        channelLayers.Clear();
        foreach (var child in field.GetChildren()) if (!built.Contains(child)) channelLayers.Add(child);
        GD.Print("live: remote layer ready");
    }

    internal void OnFieldTreeExiting(RemoteLayer layer)
    {
        if (layer != null && !IsInstanceValid(layer)) return;   // a channel swap took this one down before the field went
        if (remote == layer)
        {
            // WorldService::FUN_141bbc580 (worldservice_1.cpp:10029-10075): every field actor runs PCBase::vfunc_15
            // (AdditionalCliList::ClearAll) while still in the maps, before the field objects and target bar clear
            layer.UnloadFieldBuffs(() =>
            {
                DropOwnHelperBuffs();   // the own mount and guide are field actors too: their lists' ClearAll, on this field's effects
                layer.OwnRemovals.FieldLeft();
                remote = null;
                PcHud.Clear();
                mentoring?.ClearRoles();
                ownTails?.Set.Clear();   // ~PC (pc.cpp:785-789): old field's own tails go with its layer only
                ownTails = null;
                ownTailsAgain = true;
                guide?.StopAndUpdate();
                OwnBuffList?.ForgetEffects();
            }, TargetBar);
            return;
        }
        guide?.StopAndUpdate();
        OwnBuffList?.ForgetEffects();
        TargetBar?.UntrackAll();
    }

    /// <summary>
    /// Every own state's record ends with the body whose state manager held it, without a send. A new MyPC (the re-add's
    /// OnAddUser, scenestategame.cpp:11115-11120; a field change's LoadMap teardown FUN_141bbc580, worldservice_1.cpp:9963,
    /// SetMyPC(0)) starts with none of the old body's states, and the old body goes without the current state's vfunc_5
    /// (WorldService::OnObjectCreated, worldservice_1.cpp:3126-3145). So no completion request goes out (recall, ride or pet
    /// item, react, the interaction casts, home convenient, tree watering, cash and taxi calls) and no leave notice shows (the
    /// cash call's "not used"). The homemade and nurturing records end quietly too (their exits send nothing).
    /// Deliberate deviation: the own cast bar is hidden here. Client: HUD vf2 (UISwfEntityManager::vfunc_2,
    /// uiswfentitymanager.cpp:428-444, called at worldservice_1.cpp:3140-3141) calls the empty UISwfEntity slot 11
    /// (uiswfentity.cpp:365-367; UICastingBar does not override it, uicastingbar.h:48-55) on the bar; the gauge only ends through
    /// its own timer (UICastingBar::vfunc_15), which runs out the full duration and calls back a listener that went with the old
    /// body (the state casts' listeners, stateinteractdata.cpp:467/670/759; the same raw listener in UICameraEditDialog,
    /// uicameraeditdialog.cpp:956-960). We hide it at once and keep no listener.
    /// The same-field portal move does not come here: OnUserMoveByPortal (scenestategame.cpp:5775-5795) moves the same MyPC
    /// (FUN_141528e50), so its states go on.
    /// </summary>
    void EndOwnStateRecords()
    {
        summonCast?.Cancel();
        recallCast?.Cancel();
        autoInteraction?.Cancel();
        InteractObjects?.CancelCast();
        InteractNpcs?.CancelCast();
        reactState?.End();
        EndTaxiCall();
        cashCall?.EndWithBody();
        cashCall = null;
        homeCall?.LeaveState();
        homeCall = null;
        treeWatering?.LeaveState();
        treeWatering = null;
        ResetHomemadeOnLeave();
        ResetNurturingOnLeave();
    }

    /// <summary>SetMyPC(0) of a field change (RequestFieldEnter in game, GameToGame): the own PC's running invincible ends with
    /// it (<see cref="DropOwnPcInvincible"/>), the old field's player stops sending and the own object is unknown until the
    /// new field's FieldAddUser. A running ride item summon (StateSummon) goes with the old MyPC: its bar is cancelled and
    /// nothing is sent. With <paramref name="keepBody"/> the node and what it wears stay for the new channel's
    /// (<see cref="RebindChannelBody"/>); everything else of the old MyPC ends the same.</summary>
    void DropOwnPc(bool keepBody = false)
    {
        DropOwnPcInvincible();
        OwnRideAction = null;   // ~PC: the new MyPC starts with m_spB00 null (pcbase.cpp:790)
        ClearOwnRideLook();     // and m_spB18 (RideeItemInfo) null
        rideReturn.Clear();     // and the new MyPC with m_sp1608 null
        pendingOwnRide = null;
        OwnNoBoarding = false;  // ~PC: a new PC starts with m_b1224 false (pc.cpp:646)
        ReleasePc.Clear();      // and a new ReleasePCAction with m_n18 0 (actionkeyobject.cpp:2383)
        EndOwnStateRecords();
        DropTreeWatering();     // the watering facts are the field's
        CubeNotices.DropOwnPc();   // a new MyPC starts with m_n15e4 0 (mypc.cpp:879)
        if (player != null && IsInstanceValid(player))
        {
            player.SwimEffectsFree();
            player.StateEffects.StopAll();   // ~State (@0x1417b7dc0, state.cpp:574-577): FUN_1417b9310, the kept state effects stop
            player.PlayInstrumentFx.Drop();   // the StatePlayInstrument kept effects too, without STOP_MUSIC (pcbase.cpp:855-866); Player._ExitTree repeats it as a fallback
            player.InstrumentModels.Drop();   // its models and held item too (vfunc_5 does not run)
            player.FishingModels.Drop();      // StateFishing chair, effect and held rod too
            if (!keepBody) { player.Live = false; player.DeadFlag = false; }
        }
        // ~PC (pc.cpp:761) runs for the own PC too: its team PvP row goes offline (FUN_14101c0b0)
        if (OwnFieldCharacterId is long ownCharacter) PvpManager.Teams.MarkOffline(ownCharacter);
        channelBody = null;
        if (!keepBody)
        {
            player = null;
            ownGear.BodyDropped();   // the dropped body wore it; the next body is spawned without it (Field.SpawnPlayer)
            ownCostume.Clear();      // ~PC (pc.cpp:730): CostumeManager belongs to the PC
        }
        selfObject = -1;
        OwnHideAndSeek = null;   // the record is the PC's (PC::GetHideAndSeekInfo)
        hideAndSeekRecords.Clear();
        mentoring?.ClearRoles();   // WorldService::FUN_141bbc580 destroys every PC with its role (worldservice_1.cpp:10072) and the MyPC (:10104)
        WaterGunInfos.Clear();   // the record is the PC's (PC::GetWaterGunInfo)
        OwnSkins.Clear();        // and so are the skins (PC m_kSkinValues, m_spTailCount)
        ResetBannerAction();
        Home.Clear();   // ~MyPC: m_sp1618 = 0 (mypc.cpp:897)
        HomeReturnMap = 0;   // a new MyPC starts with m_n1640 0 (mypc.cpp:880)
        OwnPassengers.Clear();   // ~MyPC drops m_mapB28 with the pc
        DropOwnSkillSets();      // ~MyPC's skill system
        ownTails?.Set.Clear();   // ~PC (pc.cpp:785-789) / WorldService::FUN_141bbc580 (worldservice_1.cpp:10104)
        ownTails = null;
        ownTailsAgain = false;
        bindPending = false;
        selfAddAt = null;
    }

    /// <summary>
    /// RequestFieldEnter in game (CSceneStateGame::OnRequestFieldEnter @0x14170f930, scenestategame.cpp:2335), the same
    /// packet the login's entry ends with. An error shows GetFieldMoveErrorMessage's box and changes nothing. Error 0:
    /// WorldService::LoadMap(map, 1, nPortal) — the old field's teardown (FUN_141bbc580, worldservice_1.cpp:9963: every
    /// object, PC, npc, effect and the own MyPC (SetMyPC(0)) go; the loading screen starts, CUIService FUN_141adb900) and
    /// the new field's load — which here is the scene change every field load takes (FieldContents.ServerMove, the
    /// portal move's path: the loading screen, then the field scene with the entry as its move). UITalkManager
    /// FUN_141b21390 ends the talk (m_nTalking, m_nSpecialNpc = 0). The own object comes again with the new field's
    /// FieldAddUser (OnAddUser builds a new MyPC); the sync number stays until the server sends one (OnSyncNumber,
    /// networkservice.cpp:799, is not reset by the move).
    /// LoadMap returns at once when the field is still loading the same map (worldservice_1.cpp:3295, m_state 2 and the
    /// same map id): a repeat entry for the map in load changes the entry's values only; the load goes on with the first
    /// entry's portal, and its field-loaded sends and answer go out once (<see cref="Ms2.Net.FieldEntry.Enter"/>).
    /// Persistent HUD dialogs kept across field moves (CUIService::FUN_141adc400, uiservice.cpp:1574) stay open via
    /// <see cref="Ms2.Ui.UiController.ReopenedAtFieldEnter"/> (DialogGates.CloseClosable); GFxSceneService::FUN_1422ba0d0
    /// (gfxsceneservice.cpp:147) only forwards vfunc_52 to UISceneEntity::vfunc_52 with no leaf override in UISceneGame.
    /// STILL-OPEN: DAT_143ab2890 = 0 (the free-roam test field flag) and FUN_140930ba0's group type (DAT_143ab2888; the
    /// room id is kept for the battle records' chaos test). <see cref="EnterInstanceSubScene"/> does SetSubScene(0x6200086)
    /// when the instance type (DAT_143ab287c, the entry's second byte or the last good entry's after an error) is 0xd.
    /// </summary>
    void OnRequestFieldEnter(RequestFieldEnter f)
    {
        // a refused entry or the loading map again keeps the field's breakables and lifts; a new field resets them
        var taken = Ms2.Ui.FieldEnter.Take(fieldEntry, f, Breakables, Liftables, LiftTargets, Vibrates); // perf-ok: FieldEnter.Take is a static method, not LINQ
        if (taken == Ms2.Ui.FieldEnterResult.Refused)
        {
            string text = Ms2.Ui.FieldMoveError.Text(f.Error, Ms2.Ui.Hud.MessageBoxData.CommonByKey);
            GD.Print($"live: RequestFieldEnter error {f.Error}");
            Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(text, 0, null, "");   // ShowMessageBox(GetFieldMoveErrorMessage(err), 0, 0, L"")
            EnterInstanceSubScene(entry?.Field);
            return;
        }
        entry = entry with { Field = f };
        dungeonRoomId = f.DungeonId;                    // FUN_140930ba0: DAT_143ab2884
        if (chosen != null) chosen.User.MapA = f.MapId;
        if (taken == Ms2.Ui.FieldEnterResult.LoadingAlready)
        {
            GD.Print($"live: RequestFieldEnter in game: map {f.MapId} is loading already, the load goes on (pos {f.Position} portal {f.Portal})");
            EnterInstanceSubScene(f);
            return;
        }
        // a new field: no region skill or trigger object survives it (an error or the loading map again keeps the field)
        LeaveField();
        // the old field's own player stops sending: SetMyPC(0) until the new field's FieldAddUser
        DropOwnPc();
        moveClock.Restart();
        NewFieldPortals(f.MapId);
        NewFieldInteractObjects(f.MapId);
        NewFieldReactors();
        NewFieldMaids();
        guide?.QueueOccurrence(GuideOccurrence.FieldId, f.MapId);   // OnRequestFieldEnter after LoadMap (scenestategame.cpp:2353)
        GD.Print($"live: RequestFieldEnter in game: map {f.MapId} type {f.FieldType} instance {f.InstanceType}/{f.InstanceId} dungeon {f.DungeonId} pos {f.Position} portal {f.Portal}");
        LastCombatTime = -1;
        FieldMoveStarted?.Invoke(f);
        Ms2Godot.World.FieldContents.ServerMove(GetTree(), f.MapId);
        EnterInstanceSubScene(f);
    }

    /// <summary>OnRequestFieldEnter's end (scenestategame.cpp:2359-2361), after a good or a refused entry: with the last good entry's instance type
    /// 0xd the sub scene becomes 0x6200086 (SetSubScene returns at once when it already is). Another sub scene replaces it; the talk and the cut
    /// scene end for the field's (<see cref="Ms2.Ui.MovieLayers.EnterTalk"/>).</summary>
    static void EnterInstanceSubScene(RequestFieldEnter lastGood)
    {
        if (lastGood is { EntersInstanceSubScene: true }) MovieLayerHost.Layers.EnterSubScene(SubSceneId.InstanceEntry);
    }

    /// <summary>
    /// The old field's state goes: LoadMap tears the old map down (LoadMap -> FUN_141bbc1d0 -> FUN_141bbc580,
    /// worldservice_1.cpp:3320, :3353), and OnGameToGame runs the same FUN_141bbc580 (networkservice.cpp:953). It clears the
    /// region skills (m_3a0, worldservice_1.cpp:10068), the field properties (:10093) and fishing (:10132).
    /// </summary>
    void LeaveField()
    {
        // StateUseFurniture::vfunc_5 runs before the old field's effects are cleared (its end effect, its kept start effect)
        if (player != null && IsInstanceValid(player)) player.LeaveUseFurniture();
        regionSkills.Clear(); RegionSkillLog.Clear(); ClearFieldEffects(); pendingTriggers.Clear(); triggerField = null; ClearGuideCamera();
        homeUgcMap = 0; homeUgcGroup = 0; cubeLocksTriedThisField = false;
        ForgetProxies();
        ResetOwnGems();            // the old MyPC's gem effects go with it
        EffectNifs.Clear();        // the field's load empties m_848 (WorldService::FUN_141bcda90, worldservice_1.cpp:6950)
        FieldProperties.Clear();   // ClearFieldProperties on field leave (worldservice_1.cpp:5368)
        RandomTargetEffects.Stop(0); randomTargetHost?.Clear(); randomTargetHost = null; RandomTargetEffects.Host = null;   // WorldService::LoadMap (worldservice_1.cpp:3324)
        // a trigger that moves the player with the cinematic key group on leaves it there
        Cinematic.FieldUnloaded();
        Movie.FieldLeft();      // the trigger that would answer the movie's skip or end stays behind
        FishingFieldLeft();     // FUN_141bbc580 (worldservice_1.cpp:10132) → FUN_140cdac20: fishing ends with the old field
        ClearUgcBanners();      // FUN_141bbc580 empties the banner map m_708 (worldservice_1.cpp:10084)
        ClearQuestUserFind();   // drop polled user_find target, candidates, and caption on field leave / migration
        World.FieldContents.Current?.UgcBalls?.Manager.Clear();   // and the movers m_738, the home balls (:10082)
        EndTaxiCall();          // the call's state goes with the old field's own player (0x6a does not run on in the new field);
                                // its vfunc_5 shows the body the 0x67 step hid, as the new field's MyPC is
        TriggerEditor.Reset();  // the editor's dialog goes with the field's UI; the server's field leave releases the cube
    }

    /// <summary>A FieldRemoveUser took the own player out of the field it is in (WorldService::FUN_141bbb7f0; not a field's teardown).</summary>
    public event Action OwnPcRemoved;
    /// <summary>Raised when an in-game RequestFieldEnter starts a field move (the field scene is about to change).</summary>
    public event Action<RequestFieldEnter> FieldMoveStarted;
    /// <summary>Raised when the entry's answer went out: the field is loaded (the time since the move's RequestFieldEnter, ms; 0 at login).</summary>
    public event Action<int, long> FieldEntered;
    readonly System.Diagnostics.Stopwatch moveClock = new();
    /// <summary>The entry the client is in (or loading).</summary>
    public RequestFieldEnter CurrentEntry => fieldEntry.Current;
    /// <summary>What the field's LoadUgcMap stored (CubeMapInformationService: the owner FUN_1410c3180, the plot mode f330
    /// FUN_1410c3650, the house setting, permissions and layouts); cleared on each new field load.</summary>
    public Ms2.Net.CubeMapInfo CubeMap => fieldEntry.CubeMap;

    /// <summary>UIGameMenuDialog::MarkDirty: the game menu runs RefreshMenu on its next frame (ItemUse modes 4 and 7, a raised level).</summary>
    public Action GameMenuDirty;

    /// <summary>A raised level of any PC (OnLevelUp, scenestategame.cpp:9534): the inventory dialog, when it exists, runs
    /// UpdateButtonState.</summary>
    public Action InventoryButtonsDirty;

    /// <summary>FUN_1419f37f0(1) (uimainplayerinfo.cpp:1527) for the own PC's premium club time (OnPremiumClub mode 0,
    /// scenestategame.cpp:8436-8437): the quick slots' gray state is queued, so a VIP item on a slot follows the new IsVip.</summary>
    public Action QuickSlotGrayDirty;

    /// <summary>The picked-up item's reward toast (UIRewardNotify::FUN_141abfa10): item id, grade, the item's own name
    /// (CItem::FUN_140527b10 of the dropped item's record: a UGC look, a music title or a pet name) and CItem::GetIconPath (a UGC look's design
    /// icon, a pet gem's pet icon); null is the table's.</summary>
    public Action<int, int, string, string> PickupRewardSink;

    /// <summary>An npc talk's reward item toast (UITalkManager::OnRewardItems to UIRewardNotify::FUN_141abfa10): item id and grade.</summary>
    public Action<int, int> TalkRewardSink;
    /// <summary>An npc talk's exp and meso toasts (OnTalkPacket mode 3 subs 6 and 7, uitalkcinematic.cpp:1023-1024).</summary>
    public Action<long> TalkExpSink, TalkMesoSink;

    /// <summary>UITalkManager's m_reward and the notices it raises: kept over a field change, as the client's manager is.</summary>
    public Ms2.Ui.Hud.TalkRewardIntake TalkRewards => talkRewards ??= new()
    {
        ItemNotice = (id, grade) => TalkRewardSink?.Invoke(id, grade),
        ExpNotice = v => TalkExpSink?.Invoke(v),
        MesoNotice = v => TalkMesoSink?.Invoke(v),
    };
    Ms2.Ui.Hud.TalkRewardIntake talkRewards;

    /// <summary>OnItemScript mode 4's cash coupon toast (UIRewardNotify::FUN_141ac1d10): the item id.</summary>
    public Action<int> CashCouponSink;

    /// <summary>ItemScript modes 0 and 5, the Lullu box's and the gacha's result (their dialogs' vfunc_79); live only.</summary>
    public event Action<ItemScriptBoxResult> ItemScriptBoxResulted;
    /// <summary>ItemScript subs 2 and 3, read as the open treasure map dialog reads them.</summary>
    public event Action<ItemScriptTreasureMap> ItemScriptTreasureMapped;

    /// <summary>
    /// CDropItem::OnPickedUp with the local player as picker (dropitem.cpp:1007-1020), after the get sound: the reward toast for an
    /// item of rarity 1 or more that is not a meso, a token or a merat (<see cref="DropPickup.Toasts"/>), then guide trigger 0xc with
    /// the item id when the item is valid (<see cref="DropPickup.GuideCounts"/>).
    /// </summary>
    void DropPickedByMe(FieldAddItem item)
    {
        bool toast = DropPickup.Toasts(item.ItemId, item.Rarity, item.IsMeso);
        if (toast) { var look = PickedItemLook(item); PickupRewardSink?.Invoke(item.ItemId, item.Rarity, look?.Name, look?.Icon); }
        var k = Kinds();
        bool pet = k.ExtraOf(item.ItemId) is { } x && x.HasFlag(ItemExtra.Pet);
        var p = triggerField?.Packs;
        var itemData = p != null ? Ms2.Ui.GameTables.Shared(p, GameOptions.StringLanguage).Items.Get(item.ItemId) : null;
        bool isScore = itemData?.IsScoreItem ?? false;
        bool customNote = itemData?.CustomNote ?? false;
        var rec = item.Item;
        bool hasMusic = rec?.HasMusic ?? false;
        bool emptyCustom = isScore && customNote && hasMusic && string.IsNullOrEmpty(rec.MusicWriter);
        bool counts = DropPickup.GuideCounts(rec?.ExpiryTime ?? 0, ServerTime, pet, k.HasMaidId(item.ItemId),
            isScore, customNote, hasMusic, emptyCustom, rec?.RemainUses ?? 0, rec?.MusicState ?? 0);
        if (counts) guide?.AddTrigger(GuideTrigger.ItemPickup, item.ItemId, 0);
        if (LiveCheck) GD.Print($"live: picked up item {item.ItemId} rarity {item.Rarity}: toast {toast} guide {counts}");
    }

    /// <summary>A picked-up drop's toast name and icon (<see cref="Ms2.Ui.Hud.RewardNotifyController.PickedItemLook"/>); null without a record.</summary>
    (string Name, string Icon)? PickedItemLook(FieldAddItem drop)
    {
        var p = triggerField?.Packs;
        if (drop.Item == null || p == null) return null;
        return Ms2.Ui.Hud.RewardNotifyController.PickedItemLook(drop.Item, Ms2.Ui.GameTables.Shared(p, GameOptions.StringLanguage));
    }

    /// <summary>The own Stat (0x2E; CSceneStateGame::OnStat, scenestategame.cpp:9424): health, spirit and stamina reach the HUD data.</summary>
    void ApplyStat(PlayerStat st)
    {
        var hud = StubHudData.Instance;
        if (st.TryGet(PlayerStat.Health, out long hm, out long hc))
        {
            hud.Player.HpMax = hm; hud.Player.HpCurrent = hc;
            // PC::vfunc_74 on the own PC (MyPC has no override): HasPvPPoint, then the observer's SetFighterHp
            if (OwnPvp.HasPoint && OwnFieldCharacterId is { } own) FieldPvpHpChanged?.Invoke(own, hc, hm);
        }
        if (st.TryGet(PlayerStat.Spirit, out long sm, out long sc)) { hud.SpMax = (int)sm; hud.SpCurrent = (int)sc; }
        if (st.TryGet(PlayerStat.Stamina, out long em, out long ec)) { hud.EpMax = (int)em; hud.EpCurrent = (int)ec; }
        if (LogPackets) GD.Print($"live: Stat hp {hud.Player.HpCurrent}/{hud.Player.HpMax} sp {hud.SpCurrent}/{hud.SpMax} ep {hud.EpCurrent}/{hud.EpMax} ({st.Values.Count} attribute(s))");
    }

    /// <summary>The field is built and shown: the end of the field load (CSceneStateGame::vfunc_1, scenestategame.cpp:1995-2001)
    /// sends RequestLoadUgcMap, then Ugc 0x12 (<see cref="Ms2.Net.FieldEntry.FieldLoaded"/>). ResponseFieldEnter waits for the
    /// server's LoadUgcMap (<see cref="OnLoadUgcMap"/>) or the field's cubes (<see cref="FieldCubesMade"/>), as the client's.</summary>
    public void FieldLoaded()
    {
        if (entry == null) return;
        fieldEntry.FieldLoaded(Send);
        entryHold.Loaded();
    }

    /// <summary>ResponseFieldEnter went out (from LoadUgcMap or the cube drain); <paramref name="first"/> when the entry had
    /// no answer yet: the field entry is done.</summary>
    void FieldAnswered(ResponseFieldEnter answer, bool first)
    {
        if (answer == null || !first) return;
        if (ChannelBodyWaits) entryHold.Answered();
        // MyPC::FUN_1415302e0's tables, loaded with the field rather than at the first placement, after the answer so the
        // field entry does not wait on them; a failed load stays null (ConfirmPlacement stops at InventoryCheckOpen) and is
        // tried again at the next field
        EnsureCubeLocks();
        long ms = moveClock.IsRunning ? moveClock.ElapsedMilliseconds : 0;
        moveClock.Reset();
        GD.Print($"live: ResponseFieldEnter sent, portal {answer.Portal}, map {fieldEntry.Current.MapId}{(ms > 0 ? $", {ms} ms after the move's RequestFieldEnter" : "")}");
        FieldEntered?.Invoke(fieldEntry.Current.MapId, ms);
        WatchQuestAutoStart();
        // FUN_1413bd5c0 (NotifyCompleteMyPC): a member with the invite right asks for the guild's join requests, the
        // client by its own name (HasMemberPermission(GetMyName(), 2)). The notify comes when the local PC's load
        // completes (MyPC::vfunc_10, mypc.cpp:1004); this rides the field-loaded response, a moment sooner — the ask
        // and its answer are the same either way. STILL-OPEN: the notify's own point.
        string myName = Session.Characters?.FirstOrDefault(c => c.User.CharacterId == CharacterId)?.User.Name;
        if (Guilds.InGuild && myName is not null && Guilds.HasMemberPermission(myName, 2)) Guilds.ListRequests();
    }

    /// <summary>Movement out: the player's record packets and state changes become UserSync (0x12) and State (0x80); its offline
    /// server emulation turns off. The cadence and content are the player's own (PlayerFallReturn.StateSync), not a second copy.</summary>
    /// <summary>Fire-and-forget send whose failure is logged (an unmapped op under the profile, a closed socket) instead of going unobserved.</summary>
    void Send(Ms2.Net.Wire.IOutPacket pk)
    {
        var g = game;
        if (g == null) return;
#if MS2_TESTHOOKS
        SendTap?.Invoke(pk);
#endif
        g.SendAsync(pk).ContinueWith(t => EngineCalls.Warn($"live: send {pk.GetType().Name} failed: {t.Exception?.GetBaseException().Message}"),
            System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>UITypingGameDialog::SuccessGameProgress / FailGameProgress (uitypinggamedialog.cpp:308-325): the typing game's result.</summary>
    public void SendTypingGameResult(bool success) => Send(new Ms2.Net.Packets.TypingGameResultTrigger(success));

    /// <summary>The own FieldAddUser makes the MyPC (OnAddUser, at the login's field and after each move); it sends movement
    /// from then on. The field's player node may come a frame later than the packet: the bind waits for it.</summary>
    bool bindPending;
    (System.Numerics.Vector3 Position, float RotZ, int StandCell)? selfAddAt;   // the own FieldAddUser's position, facing and stand cell, until the bind

    /// <summary>OnAddUser makes the MyPC at the packet's position (scenestategame.cpp:11136-11147: kPos.z += 25, vfunc_19,
    /// the facing vfunc_21), then snaps it down to the ground (:11174-11181), as for the other players
    /// (<see cref="RemoteLayer.SpawnPoint"/>). The RequestFieldEnter position only goes to the world service before the map
    /// loads (OnRequestFieldEnter, scenestategame.cpp:2348); where the two differ (a trigger's move to a portal of
    /// another field), the player stands at the FieldAddUser's.</summary>
    void PlaceAtAddUser(Player found)
    {
        if (selfAddAt is not { } add) return;
        selfAddAt = null;
        var g = new Vector3(add.Position.X, add.Position.Z, -add.Position.Y);
        var at = remote?.SpawnPoint(g) ?? g + Vector3.Up * 25f;
        found.GlobalPosition = at; found.SpawnPoint = at;
        // OnAddUser makes a fresh MyPC / GameObjectController (scenestategame.cpp:11119, pcbase.cpp:914-916;
        // m_nCollisionFlags = 0, empty hit report, unit_14123f5b0_gameobjectcontrollerphysxhelpers.cpp:36): clear any
        // ground contact the pre-bind Player picked up during field load so PCBase::vfunc_68's still skip does not hold
        // the body in mid-air when SpawnPoint's overlap test leaves it above the floor.
        found.ResetMotion();
        found.CameraSnap?.Invoke();
        double a = add.RotZ * Math.PI / 180;
        found.Face(new Vector3((float)Math.Sin(a), 0, (float)Math.Cos(a)));
        found.SetStandCell(add.StandCell);   // FUN_141678300 (scenestategame.cpp:11288)
        GD.Print($"live: MyPC at the FieldAddUser position {add.Position} -> godot {at}");
    }

    void TryBindPlayer()
    {
        if (!bindPending) return;
        var found = GetTree().Root.FindChild("Player", true, false) as Player;
        if (found == null || found.IsQueuedForDeletion()) return;
        bindPending = false;
        if (ChannelBodyWaits && found == channelBody) { RebindChannelBody(found); return; }
        channelBody = null;
        bool again = found == player && player.Live;   // a repeat of the own FieldAddUser on the same field
        if (again) SyncDeadFlag();   // its health first: the placement below must not run on the old body's flag
        PlaceAtAddUser(found);
        CubeCraft.ModelAttached();   // PC::vfunc_12 (pc.cpp:844-852): a craft that waited for the model is made
        if (again)
        {
            // the new MyPC has none of the old body's states (WorldService::OnObjectCreated drops it with its state manager,
            // worldservice_1.cpp:3126-3145): every own state record ends with it, without a send
            EndOwnStateRecords();
            // the new MyPC's action keys are its own (MyPC::m_kActionKeys, mypc.h:288; Unk_ActionKeyManager's constructor,
            // actionkeyobject.cpp:505-536): a new ReleasePCAction and QuestUserFindAction, both with m_n18 0
            ReleasePc.Clear();
            ClearQuestUserFind();
            // the old body's tomb goes with its CBreakableObject (PC::m_spFC8, ~CBreakableObject DestroyEntity,
            // breakableobject.cpp:147-177); the new body was never in StateDead and builds none
            if (Tomb != null && IsInstanceValid(Tomb)) Tomb.QueueFree();
            ReapplyOwnRideOnAddedAgain();
            if (triggerField != null && IsInstanceValid(triggerField)) triggerField.ApplyFieldFog();   // WorldService::OnObjectCreated (worldservice_1.cpp:3135): a fog effect's end values go
            player.EnterAddedAgain();
            ownBuffSkillSets?.Flush();   // above the mount's set (ReapplyOwnRideOnAddedAgain)
            return;
        }
        BindPlayer(found);
        RefreshHomemadeCubeSounds();   // CHomemadeCubeObject::vfunc_4 once MyPC exists on the field
        ReplayOwnSetEffects();   // the new body: the set's effects, ground and name go on it
        AutoFindOwnPcIn();   // MyPC::vfunc_12 (mypc.cpp:1016): StartAutoFind (LiveSession.AutoFind.cs)
        SyncCarriedModel();   // a new body: the craft's carried model goes on it
    }

    void SendSync(System.Collections.Generic.List<(StateSync Record, int Tick)> records, bool ride)
    {
        if (game == null || channelBody != null) return;   // the new channel's server does not know the body yet
        var pk = new UserSyncOut { SyncNumber = syncNumber, ServerTick = game.Session.ServerTick, ClientTick = game.Session.ElapsedMs, Ride = ride };   // state.cpp:491-493: GetServerTick, then GetElapsedTime
        foreach (var r in records) pk.Records.Add(r);
        Send(pk);
        var l = records[^1].Record;
        if (LogPackets) GD.Print($"live: {(ride ? "RideSync" : "UserSync")} sent, {records.Count} record(s), last state {l.State} pos ({l.Position.X},{l.Position.Y},{l.Position.Z}) sync {l.SyncNumber}");
        if (SyncTrace)
            foreach (var (r, tick) in records)
                GD.Print($"live: sync out state 0x{r.State:x2} sub {r.SubState} move flags {r.Animation} rotation {r.Rotation} pos ({r.Position.X},{r.Position.Y},{r.Position.Z}) tick {tick} frame {Engine.GetProcessFrames()}");
    }

    /// <summary>MS2_LIVE_SYNC_TRACE=1: each own sync record sent is logged (state, sub state, move direction flags, rotation).</summary>
    static readonly bool SyncTrace = TestHooks.Env(Hook.LIVE_SYNC_TRACE) == "1";

    /// <summary>Field property 3's apply or unapply on the local player (GetLocalPlayer null: nothing, fieldpropertycli.cpp:149).</summary>
    void OnHideMyPC(bool on)
    {
        if (player != null && IsInstanceValid(player)) player.SetHideMyPC(on);
        if (LiveCheck) GD.Print($"live: hide my pc {(on ? "on" : "off")}, own player {(player != null ? (player.HasHideReason(Player.HideReasonField) ? "hidden" : "shown") : "none")}");
    }

    /// <summary>Field property 4's apply or unapply on the local player (GetLocalPlayer null: nothing, fieldpropertycli.cpp:179):
    /// AddStateFlags or RemoveStateFlags of 0x400, which closes the move gate (PCBase::vfunc_63).</summary>
    void OnLockMyPC(bool on)
    {
        if (player == null || !IsInstanceValid(player)) return;
        if (on) player.AddStateFlags(Ms2.Ui.Hud.FieldProperties.LockMyPCStateFlag);
        else player.RemoveStateFlags(Ms2.Ui.Hud.FieldProperties.LockMyPCStateFlag);
        if (LiveCheck) GD.Print($"live: lock my pc {(on ? "on" : "off")}, own player {(player.CanAct ? "free" : "held")}");
    }

    void BindPlayer(Player found)
    {
        player = found;
        found.MoveSpeed = OwnMoveSpeed;
        // the Maple2 server sends the field's property list after the own FieldAddUser, so the client's local player is there
        // when kind 3 applies (fieldpropertycli.cpp:149); ours is built after the field, so a kind 3 that came first applies now
        if (FieldProperties.HidesMyPC) OnHideMyPC(true);
        if (FieldProperties.LocksMyPC) OnLockMyPC(true);   // likewise kind 4
        InitOwnSkillSets();      // the new MyPC's CSkillSystem::Init
        OwnLookChanged?.Invoke();   // OnAddUser's CreatePortraitPC (scenestategame.cpp:11297): the portrait copies the new MyPC
        if (HeldItem.Held || ownCostume.Items.Count > 0) RedressOwn();   // the AddUser hold (PC::vfunc_12, pc.cpp:853-855) or an early costume buff can come before the body is dressed
        player.Live = true;
        player.WalkRecordByAge = game?.Profile.IsGms2 ?? false;   // the recorded GMS2 client's walk cadence, see Player.WalkRecordByAge
        player.Gms2InstrumentRecord = game?.Profile.IsGms2 ?? false;   // the GMS2 instrument record, see Player.Gms2InstrumentRecord
        player.TaxiHold = TaxiHoldsMove;
        player.CallRuns = CallRuns;
        player.InInteractionState = inInteractionStateFn ??= InInteractionStateNow;
        player.ServerStateHold = ServerStateHoldsBody;
        player.ServerStateRuns = ServerStateRuns;
        player.ServerState = () => ServerStateRuns() ? Me.State : 0;
        player.JumpLimit.Applies = Ms2.Ui.JumpLimit.HousePermission(() => CubeMap, () => OwnAccountId, Party);
        player.JumpLimit.Refused = () =>
        {
            string text = Ms2.Ui.Hud.MessageBoxData.Common(Ms2.Ui.JumpLimit.NoticeId);   // BlockFormat(0x60)
            if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
            FieldAudio.Instance?.PlayUi(Ms2.Ui.Skills.CastNotice.NotThisPlaceSound);
        };
        player.SwimTubes.Start = StartOwnSwimEffect;
        player.SwimTubes.Stop = StopKeptEffect;
        player.SwimTubes.Scope = OwnSwimEffectScope;
        player.SwimDashEffectStart += StartSwimDashEffect;   // the body's own StateSwimDash (Player.StartSwimDash)
        player.SwimDashEffectStop += StopSwimDashEffect;
        player.GlideEffectStart = StartGlideEffect;   // the body's own StateGlide (Player.StartGlide)
        player.GlideEffectStop = StopGlideEffect;
        player.DeadExit += StopDeathEffect;     // StateDead::vfunc_5 (statedead.cpp:179-181)
        WireNurturingPlayer(player);
        ownStateExit.SequenceLength ??= OwnSequenceSeconds;
        ownStateExit.SequenceCycle ??= n => player != null && IsInstanceValid(player) ? player.SequenceCycle(n) : default;
        ownStateExit.ActionLength ??= n => player != null && IsInstanceValid(player) ? player.ActionSeconds(n) : null;
        ownStateExit.ActionNameAt ??= (type, index) => player != null && IsInstanceValid(player) ? player.Anims?.NameAt((Movement.ActionAnims.Act)type, index) : null;
        ownStateExit.SummonRideeDurationMs = SummonRideeDuration;   // Client::Constants SummonRideeDuration and RecallCastingTime
        ownStateExit.RecallCastingTimeMs = Constants()?.Int("RecallCastingTime", 5000) ?? 5000;
        player.SetBattleStance(SelfInBattle);
        player.ServerTick = () => game?.Session.ServerTick ?? 0;
        player.CameraModeType = () => triggerField != null && IsInstanceValid(triggerField) ? triggerField.CameraModeId : 2;
        player.InteractAnimEnded += () => { reactState?.SequenceEnded(); InteractObjects?.EndOwnResult(); };   // StateInteraction::EndOfSequence (0x8b / 0x8c)
        player.StateSyncOut += records => SendSync(records, false);
        player.RideSyncOut += records => SendSync(records, true);   // StateRideeController::vfunc_0 (state.cpp:537-562)
        player.EarlySync = () => channelBody == null && game?.Session?.Extensions.Has(Ms2.Net.Wire.ServerExtension.RemoteMotion) == true;
        player.EarlySyncOut += (record, tick, ride) => Send(new RemoteMotionOut(record, tick, syncNumber, ride));   // docs/server-extensions.md, RemoteMotion
        player.HeldStateEntered += st => HeldItem.EnterState(st, Send);
        // StateEmotion / StateEmotionIdle: CSkillSystem::IsEmotionLearned(id, 1) of the own pc, and the bore constants
        player.EmotionLearned = id => Emotions.IsLearned(id, 1, ServerTime);
        player.BoreWaitingTickMs = Constants()?.Int("BoreWaitingTick", 20000) ?? 20000;
        player.ChatBalloonDurationMs = Constants()?.Int("ChatBalloonDuration", 5000) ?? 5000;
        player.EmotionBoreChance = Constants()?.Int("EmotionBoreAnimProbability", 100) ?? 100;
        // StateIdle::UpdateIdleTimers' cinematic hold: GFxSceneService::FUN_1422b9ea0 (sub scene 0x6200041 cutscene cinematic or
        // 0x620007f game cinematic) or GFxManager::FUN_1422ae940 (UICutSceneMovie's flag, uicutscenemovie.cpp:87/121)
        player.IdleBusy = () => Ui.MovieLayerHost.Layers.CurrentSubScene is 0x6200041 or 0x620007f || Movie.IsPlaying;
        // their state effects (StateEffectMgr::GetEffects): kept on the own PC (FUN_1411a49c0, SetActor) in this field's layer
        player.StateEffects.Table = () => remote?.StateEffects;
        // the body reads these until its field is freed, some frames after DropOwnPc or OnConnectionLost cleared the session's
        // player: a dropped body keeps no new effect (~PC took the MyPC with the field)
        int KeepOnBody(string fx) => player == found && found.Visual != null ? SpawnKeptEffect(fx, found.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc) : 0;
        player.StateEffects.Spawn = fx =>
        {
            int h = KeepOnBody(fx);
            if (LiveCheck) GD.Print($"live: own state effect {fx} -> {(h != 0 ? h.ToString() : "none")}");
            return h;
        };
        player.StateEffects.Stop = StopKeptEffect;
        player.StateEffects.Scope = () => KeptEffectScope;
        player.StartFurnitureEffect = KeepOnBody;
        player.StopFurnitureEffect = StopKeptEffect;
        player.FurnitureBone = FurnitureBoneOf;
        player.FurnitureCubeTime = FurnitureSequenceTimeOf;
        // StateUseFurniture::vfunc_5 InsertEffect (stateusefurnituredata.cpp:331): the end effect plays once
        player.InsertFurnitureEffect = fx => { if (KeepOnBody(fx) is var h and not 0) ReleaseKeptEffect(h); };
        player.FurnitureExited += key => { if (game != null && !string.IsNullOrEmpty(key)) Send(new FunctionCubeUseRequest(key)); };
        player.MoveStateEntered += id => { if (player == found) BodyStateEntered(id); };   // ChangeState: the body's own state replaces the server's (a dropped body's does not)
        player.HoldLookup = (id, node) => remote?.FindHoldTarget(selfObject, id, node) ?? default;
        player.HoldItemUse = UseHeldGlider;
        player.SurvivalGround = () => GlobalSurvivalKind != 0;
        player.GrabLookup = (id, node) => remote?.FindGrabTarget(id, node) ?? default;
        player.HoldRideeCarry = id => remote?.RideeOf(id)?.Carry;
        player.HoldCameraOnRidee += HoldCameraOnRidee;
        player.HoldCameraOwn += () => triggerFieldOf(this)?.SetCameraTarget(null, true);
        WireRunX(player);
        player.HoldLeft += () => { if (game != null) Send(new RideLeaveRequest()); };   // MyPC::SendRequestRideMode4
        player.FallDamageHeight += h => { if (game != null && FieldFallDamage) Send(new StateFallDamageRequest(h)); };   // PCBase::SendFallDamage (pcbase.cpp:4350-4358)
        player.StateChangeOut += (mode, arg, pos) =>
        {
            if (game == null) return;
            Send(new StateChange(mode, arg, game.Session.ServerTick, new System.Numerics.Vector3(pos.X, pos.Y, pos.Z)));   // mypc.cpp:3661: GetServerTick
            if (LogPackets) GD.Print($"live: State sent, mode {mode} arg {arg}");
            if (mode == 0 && arg == 6 && OwnHideAndSeek is { Team: 1 }) Ms2.Ui.UiSound.Play("System_HideNSeek_Jump_01");   // StateJump::vfunc_4 (statejump.cpp:135-140): a hider's jump
        };
        player.BodyShownSet = OwnBodyShown;
        // the own FieldAddUser: the dead flag of a body with no health (scenestategame.cpp:11185), then PCBase::vfunc_10 mounts
        // the packet's ride block (vfunc_120(GetRideOnAction()), pcbase.cpp:921) before the load's queued fall past it, alive or
        // dead (pcbase.cpp:922, :3557-3567), once the state hooks above see the state change
        SyncDeadFlag();
        MountPendingOwnRide();
        ownBuffSkillSets?.Flush();   // the buff list comes after the mount (OnAddUser): its skill sets lie above the mount's
        if (LiveCheck)
        {
            int left = 3;
            void Entry(int id)
            {
                GD.Print($"live: field entry body {found.State} (state {id:x})");   // found: a fast field change drops this body before its third state
                if (--left == 0) found.MoveStateEntered -= Entry;
            }
            player.MoveStateEntered += Entry;
        }
        player.EnterLoadFall();
        PrefetchOwnCasts(triggerFieldOf(this));   // the book listed before the body was built
        OwnPlayerBound?.Invoke();
    }

    /// <summary>MS2_LIVE_PACKETS=1: print each packet this session does not read itself, and each own movement packet it sends
    /// (UserSync, RideSync, StateChange: one per step while walking); a debug switch, off by default (most received ones go to the
    /// field tracker; in a town, NpcControl alone arrives about a thousand times a second).</summary>
    internal static readonly bool LogPackets = TestHooks.Env(Hook.LIVE_PACKETS) == "1";

    /// <summary>The lines a scripted live check reads that fire per packet or per event in play (regions, other players and
    /// npcs, own casts, chat, items, exp and meso, quests, notices, event sounds): on with MS2_LIVE_AUTO=1, the switch every
    /// scripted live run sets, or with MS2_LIVE_PACKETS=1; off in a normal run, where a map's trap region alone prints its
    /// damage line many times a minute. MS2_LIVE_CHECK_LOG=0 or 1 overrides it (0 shows a scripted run what a normal run
    /// prints).</summary>
    internal static readonly bool LiveCheck = LiveCheckOn(TestHooks.Env(Hook.LIVE_CHECK_LOG),
        TestHooks.Env(Hook.LIVE_AUTO), LogPackets);

    internal static bool LiveCheckOn(string forced, string auto, bool packets) =>
        forced == "0" ? false : forced == "1" || auto == "1" || packets;

    public override void _Process(double delta)
    {
        FieldProperties.StepLights((float)delta);   // WorldService::UpdateAmbientLight/UpdateDirectionalLight (worldservice_1.cpp:9736-9737)
        RandomTargetEffects.Update((uint)Time.GetTicksMsec());   // CRandomTargetEffectController::Update (worldservice_1.cpp:9918)
        TickTimeScale();   // before the game check: a ramp started in the game still ends when the link is gone
        if (game == null) { PumpLogin(); return; }
        FreeOldLayers();
        DrainGame();   // each packet on its own: one that throws is warned and the next is handled (LiveSession.PacketFault.cs)
        if (game == null) return;   // a GameToGame let the connection go: the next server's comes with the migration
        ShutdownNotices.Tick((uint)Time.GetTicksMsec());   // the client platform's update @0x140c77e80
        TickFishing();   // CFishingManager::Update (LiveSession.Fishing.cs)
        TickFishingFloat(delta);   // StateFishingFloat (LiveSession.FishingFloat.cs)
        TickMagicGuide(delta);   // StateSkillMagicControl / StatePcGuideObjectController (LiveSession.MagicGuide.cs)
        if (PaletteHotKey != null) CubeKeys.Frame(CubeCraft.InCubeMode, CubeCraft.Guide != null);   // the palette's vfunc_15 (LiveSession.CubeLift.cs)
        guide?.OwnPcTick();   // MyPC::vfunc_53 (mypc.cpp:2976): only once the own pc is in the entered field
        TickNametag();        // MyPC::SendNametag, the end of MyPC::vfunc_53 (mypc.cpp:3007)
        LogGuideStatus();
        TickTaxi(delta);
        TickAutoFind(delta);   // the OnceCallbackTimer and FUN_1409f1cb0 (LiveSession.AutoFind.cs)
        Me.ExpireRevival((uint)game.Session.ServerTick);   // PC::FUN_141661ac0 (pc.cpp:2043), in PC's per-frame update
        if (player != null && IsInstanceValid(player)) Me.LeaveFallOnGround(player.Grounded);   // StateFall::vfunc_9, the state's update
        TickOwnStateExit(delta);
        OwnSetNameTick((float)delta);   // CEquipment::FUN_1411ebde0's 500 ms check (equipment.cpp:2081-2093)
        if (bindPending) TryBindPlayer();
        TickGameStart();   // WorldService::FUN_141bca240 (worldservice_1.cpp:817): OnGameStart once the own pc is in
        CubeCraft.Owner ??= cubeCraftOwner ??= new CubeCraftOwner(this);
        CubeCraft.GuideWorldBox ??= OwnGuideBox;
        if (CubeCraft.InCubeMode) FillCubeBuildContext();
        var guideMove = OwnGuideMove((float)delta);
        // the own construction guide's StateFloat (statefloat.cpp:74-145): its move and rise, before the craft reads its cell
        CubeCraft.FloatStep(delta, guideMove.Input, guideMove.World);
        FaceOwnGuide();
        SendOwnGuideSync(delta);     // the own guides' records after the own pc's (scenestategame.cpp:1370-1375)
        FocusOwnGuideCamera();       // CGuideObject::vfunc_127 / vfunc_128: the camera on the own guide while it exists
        CubeCraft.Update();          // MyPC::vfunc_53 (mypc.cpp:2969-2970): the craft's Update while in cube mode
        TickCubeGuideMark();
        TickConstructionGuides(delta);   // the guides' models (CConstructionGuideObject), every owner's
        Portals?.Tick((uint)game.Session.ServerTick);
        FieldCubeCells()?.TickAway(game.Session.ServerTick);   // CubeMapInformationService::OnTick's FUN_1410c9db0 (:4852)
        TickNests();            // FunctionCubeService::OnTick (functioncubeobject.cpp:2347-2353): the nests' vfunc_3
        TickQuestExpiry(delta); // CQuestManager::UpdateQuests (questmanager_2.cpp:676-677)
        TickQuestRecount();     // CQuestManager::UpdateQuests (questmanager_2.cpp:690-692)
        TickQuestAutoStart();   // CQuestManager::UpdateQuests (questmanager_2.cpp:694-696)
        TickCombatEffects();
        // FUN_140930f20 (unit_14092f420_accountsessionstate.cpp:897-909, worldservice_1.cpp:9916): clear g_143ab3150 at midnight
        if (Ms2.Net.MsTime.ZoneSet && Mastery.CheckDailyRollover(ServerTime)) MasteryEnvChanged?.Invoke();
        IdleTimer.CheckIdleTimeout();   // WorldService's update, among the sub-system updates (worldservice_1.cpp:9824)
        inGame ??= () => player != null && player.Live && channelBody == null;   // IReconnectHost.InGame: the field was entered
        if (game.InGame != inGame) game.InGame = inGame;
        // the read loop queues its last packet and then closes: with one left (or the warning of one that did not read), it is handled in the next frame and the close after it
        if (game.IsDrained) { StopCombatEffects(); autoInteraction?.Cancel(); InteractObjects?.CancelCast(); ReleasePc.Clear(); FieldRewards.Clear(); ResetHomemadeOnLeave(); ResetNurturingOnLeave(); ResetBannerAction(); mentoring?.ClearRoles(); GameLinkLost?.Invoke(); GD.PushWarning("live: game connection closed" + (game.Failure != null ? ": " + game.Failure.Message : "")); int lost = game.ReconnectEnded ? 0 : Ms2.Ui.FrontEndConnection.CodeOf(game.Failure); game.Dispose(); game = null; if (player != null) { player.Live = false; player.DeadFlag = false; } OnGameConnectionLost(lost); }   // offline fall-return emulation comes back
    }

    /// <summary>One game server packet: the read loop's, and at the entry the ones that came before the field enter
    /// (<see cref="GameEntry.Replay"/>).
    /// The branches stand in groups, tried in order. Mono gives every struct local and every copy of one its own place in the
    /// method's stack frame; with all branches in one method that was 69,040 bytes, and Mono on ARM64 ends the process when it
    /// compiles the store of a 12-byte vector that far from the frame's start.</summary>
    void Handle(Ms2.Net.Wire.RawPacket p)
    {
        try
        {
            bool own = game.Is(p, Inbound.Stat) && p.Body.Length >= 4 && BitConverter.ToInt32(p.Body, 0) == selfObject;
            if (own) OnOwnStat(PlayerStat.Read(p.Reader()));
            else remote?.Tracker.Inbound(p);     // others' users and npcs (FieldTracker keeps the rest)
            if (own) { }
            else if (HandleFieldUsers(p)) { }
            else if (HandleOwnGains(p)) { }
            else if (HandlePurseAndGames(p)) { }
            else if (HandleShopsAndQuests(p)) { }
            else if (HandlePartyAndItems(p)) { }
            else if (HandleChatAndStates(p)) { }
            else if (HandleHomeAndRide(p)) { }
            else if (HandleRecordsAndMarkets(p)) { }
            else if (HandleSkillsAndDungeons(p)) { }
            else if (HandleServicesAndPets(p)) { }
            else if (HandleDamageAndWork(p)) { }
            else if (HandleListsAndCubes(p)) { }
            else
            {
                UnhandledOpcodes?.Add(p.Opcode);
                if (LogPackets) GD.Print($"live: packet 0x{p.Opcode:X4} ({p.Body.Length} bytes)");
            }
        }
        catch (Exception ex) { PacketFault(p, game?.Profile, ex); }
    }

    /// <summary>Users and items of the field: the user list, the own character at its entry, drops and pickups. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleFieldUsers(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.FieldAddUser))
        {
            var u = FieldAddUser.Read(p.Reader(), game.Profile);
            bool self = u.User.CharacterId == entry.Enter.CharacterId;
            if (self)
            {
                AutoEquip.ResetAutoEquip();   // the new MyPC (scenestategame.cpp:11123)
                OwnKept.Clear();              // its kept cast records (PCBase m_unk_8e8) start empty (:11119)
                ResetOwnGems();               // and wears no gem effect yet (the transparency slots, the tag skin)
                SeedHomeCooldowns(u.User.StorageCooldown, u.User.DoctorCooldown);   // PC m_n1184 / m_n1188 (scenestategame.cpp:11152-11153)
                selfObject = u.ObjectId; SelfInBattle = u.InBattle; selfEmotion = u.InBattle ? 1 : 0; Me.Apply(u); ProfileImageService.ProductIcons.AskWorn(Me); OwnMoveSpeed.Apply(Me.Stats2); player?.SetBattleStance(u.InBattle);
                NewOwnSetName();   // the new MyPC's CEquipment, then its worn models load
                // Record selfAddAt before CubeCraft.Set so pre-bind OnSetCraftMode and spawn-in-cube-mode reads see the
                // unsnapped spawn position (client sets position at scenestategame.cpp:11146-11181 before vfunc_135 at
                // :11192, though SetMyPC is in OnObjectCreated at :11214).
                selfAddAt = (u.Position, u.Rotation.Z, u.StandCell);
                CubeCraft.ConstructionUnlockOnEnter ??= ConstructionUnlockOnEnter;
                CubeCraft.CraftChanged ??= SyncCarriedModel;
                if (u.CubeMode != 0) EnsureCubeLocks();
                CubeCraft.NewPc(); if (CubeCraft.Set(u.CubeMode, u.CraftMode, u.CubeItem, Me.Dead) is { } modeSound) FieldAudio.Instance?.PlayUi(modeSound);
                BuildGuidesAfterMode(u.CubeMode, u.CraftMode);
                PrepareOwnAddUserRide(u);   // OnAddUser's ride block (scenestategame.cpp:11200-11213)
                bindPending = true; TryBindPlayer();   // OnAddUser builds the MyPC
                // NotifyCompleteMyPC: CQuestManager FUN_1416ca7a0 (questmanager_2.cpp:749) once the own PC is in (MyPC::vfunc_10,
                // mypc.cpp:1004); the field answer comes before it, when the level every start check reads is not known yet
                MarkQuestAvailableDirty();
                RecountQuestProgress(true);   // MyPC::vfunc_10 (mypc.cpp:1006): UpdateQuestProgress(1)
                // a new MyPC holds nothing; PC::vfunc_12 (pc.cpp:853-855) holds the AddUser i32 (scenestategame.cpp:11218)
                HeldItem.Release();
                HeldItem.AddUser(u.HeldObject, ItemExists?.Invoke(u.HeldObject) ?? true);
            }
            if (self)
            {
                if (LiveCheck) GD.Print($"live: own buff list cleared by the own FieldAddUser, {u.Buffs.Count} listed");
                OwnBuff(null);
                foreach (var b in u.Buffs) OwnBuff(BuffPacket.FromAdd(b) with { FromList = true });
            }
            if (self) AddOwnSkins(u);
            if (self && u.Book != null) { SkillBook = u.Book; ListOwnBook(); SkillBookChanged?.Invoke(-1); }
            Mentoring.AddUser(u.ObjectId, u.User.MentorRole);   // PC::FUN_14165ffc0(proxy.m_180), scenestategame.cpp:11155, before OnObjectCreated (:11214)
            if (self) OwnPcCreated?.Invoke();
            if (self || LiveCheck) GD.Print($"live: FieldAddUser object {u.ObjectId} {(self ? "SELF" : "other")} char {u.User.CharacterId} '{u.User.Name}' pos {u.Position}");
        }
        else if (game.Is(p, Inbound.FieldRemoveUser))
        {
            var removed = FieldRemoveUser.Read(p.Reader());
            WaterGunInfos.Remove(removed.ObjectId);
            Cinematic.RemoveGameObject(removed.ObjectId);
            if (removed.ObjectId == selfObject && selfObject > 0) OwnPcRemoved?.Invoke();
            Mentoring.OnFieldRemoveUser(removed);   // CSceneStateGame::OnFieldRemoveUser (scenestategame.cpp:2387-2398): the PC and its role go together
        }
        else if (game.Is(p, Inbound.FieldAddItem))
        {
            var item = FieldAddItem.Read(p.Reader(), game.Profile);
            drops?.Add(item);
            bool made = drops?.Describe(item.ObjectId).Known == true;
            if (LogPackets) GD.Print($"live: drop object {item.ObjectId} item {item.ItemId} amount {item.Amount} rarity {item.Rarity} owner type {item.OwnerType} char {item.OwnerUid} from {item.SourceObjectId}: {(made ? "made" : "not made")}");
            DropAdded?.Invoke(item, made);
        }
        else if (game.Is(p, Inbound.FieldRemoveItem)) drops?.OnRemovePacket(FieldRemoveItem.Read(p.Reader()).ObjectId);
        else if (game.Is(p, Inbound.FieldPickupItem) && drops != null)
        {
            var pick = FieldPickupItem.Read(p.Reader(), drops.Describe);
            if (pick.Picked && pick.EpBall && pick.PickerId == selfObject && selfObject > 0)
            {
                // scenestategame.cpp:2438-2446: the own EP gauge, not the stat
                var (ep, epMax) = pick.EpGauge(Me.Stats2[PlayerStat.Stamina], Me.Stats0[PlayerStat.Stamina]);
                StubHudData.Instance.EpCurrent = (int)ep; StubHudData.Instance.EpMax = (int)epMax;
                OwnEpBallPicked?.Invoke(ep, epMax);
            }
            drops.OnPickupPacket(pick);
            if (pick.DropKnown && !pick.Picked) DropRefused?.Invoke(pick.ObjectId, pick.Mode);
            if (pick.DropKnown) DropPickupRead?.Invoke(pick);
            if (!pick.DropKnown) { if (LogPackets) GD.Print($"live: pickup object {pick.ObjectId}: no drop of this field, the rest unread"); }
            else if (LogPackets || (pick.Picked && LiveCheck)) GD.Print($"live: pickup object {pick.ObjectId} picked {pick.Picked} by {pick.PickerId}{(pick.Picked ? "" : " mode " + pick.Mode)}{(pick.Meso != 0 ? " meso " + pick.Meso : "")}{(pick.EpBall ? " ep +" + pick.Ep : "")}");
        }
        else if (game.Is(p, Inbound.UserBattle) && p.Body.Length >= 5 && BitConverter.ToInt32(p.Body, 0) == selfObject
                 && OwnCurStateId(OwnSkillStateRunsOf?.Invoke() ?? false) != StateWaitingSelect)
        {
            // CSceneStateGame::OnUserBattle (@0x141717580, scenestategame.cpp:3269-3288): SetEmotion(nEmotion), skipped
            // while the actor is in StateWaitingSelect (GetCurStateId() != 0xe, scenestategame.cpp:3276)
            int was = selfEmotion;
            selfEmotion = p.Body[4];
            SelfInBattle = selfEmotion != 0;
            player?.SetBattleStance(SelfInBattle);
            if (was != selfEmotion) BattleStanceChanged?.Invoke(selfObject, selfEmotion);   // SetEmotion's change guard (pcbase.cpp:1268)
            if (was != selfEmotion && selfEmotion == 0) KillCount?.Hide();   // MyPC::vfunc_66(0) (mypc.cpp:1063-1068): battle off hides the kill counter
        }
        else return false;
        return true;
    }

    /// <summary>Buffs, experience, item changes and the item notices. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleOwnGains(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.Buff)) OnBuff(BuffPacket.Read(p.Reader()));
        else if (game.Is(p, Inbound.ExpUp))
        {
            var e = ExpUp.Read(p.Reader());   // CSceneStateGame::OnExpUp (scenestategame.cpp:4129); no ExpectEnd: the client ignores trailing bytes
            bool rested = Me.RestExp > 0;     // :4139 bRested: DAT_143ab28a8 before the packet's
            Me.Apply(e);
            // scenestategame.cpp:4145: an npc of the packet's id keeps the gain (CNpc::FUN_141094df0), else the own PC shows it
            if (e.Mode == 0 && e.Gained > 0 && remote?.AddNpcExp(e.NpcId, e.Gained) != true) ExpGained?.Invoke(e.Gained, e.Type);
            // :4174: the own character's exp tally for any mode 0 gain, whoever kept the number (with a local player)
            if (e.Mode == 0 && e.Gained > 0 && selfObject > 0) BattleRecords.RecordExp(CharacterId, e.Gained);
            if (e.Mode == 0) ExpLogged?.Invoke(e, rested);   // :4180 FUN_1413606c0 for every mode 0 packet, a gain of 0 too
            if (LiveCheck) GD.Print($"live: exp up mode {e.Mode} +{e.Gained} exp {Me.Exp} rest {Me.RestExp}");
        }
        else if (game.Is(p, Inbound.FindFields))
        {
            var f = FindFields.Read(p.Reader());   // CSceneStateGame::OnFindFields (scenestategame.cpp:6497)
            foreach (int id in f.FieldIds) StubHudData.Instance.VisitedFields.Add(id);   // DAT_143ab3058.Add
            if (LiveCheck) GD.Print($"live: find fields {string.Join(",", f.FieldIds)}");
        }
        else if (game.Is(p, Inbound.DpsStat)) { }   // CSceneStateGame::OnDpsStat (scenestategame.cpp:4289) returns unless the CDPSMeterSystem meter runs; only UIDPSDialog starts it (dpsmetersystem.cpp:835), a developer dialog whose movie ships only in GfxDebug.m2d, so that developer log never runs here; the retail damage meters are ported
        else if (game.Is(p, Inbound.PotentialAbility)) { }   // FUN_141734930 (scenestategame.cpp:3889) has an empty body: the client does nothing with it
        else if (game.Is(p, Inbound.MyInfo)) OnMyInfo(MyInfoNotice.Read(p.Reader(), selfObject));
        else if (game.Is(p, Inbound.ItemDrop)) { }   // CSceneStateGame::FUN_141717560 (scenestategame.cpp:3262) has an empty body: the client does nothing with it
        else if (game.Is(p, Inbound.ItemUpdate))
        {
            var u = ItemUpdate.Read(p.Reader(), (obj, uid) =>
            {
                if (obj == selfObject) return (true, true, Me.EquipByUid(uid));
                var (known, eq) = remote?.EquipOf(obj, uid) ?? (false, null);
                return (known, false, eq);
            }, game.Profile);
            if (u.Own && Me.EquipByUid(u.Uid) is { } worn) OwnItemUpdated?.Invoke(worn.Id);
            if (u.Updated && u.ObjectId != selfObject) remote?.ItemUpdated(u.ObjectId, remote.EquipOf(u.ObjectId, u.Uid).Equip);
            else if (u.Updated && Me.EquipByUid(u.Uid) is { } rebuilt) RedressOwn(rebuilt.Slot);
            if (LiveCheck) GD.Print($"live: item update object {u.ObjectId} uid {u.Uid}{(u.Updated ? " (read again)" : u.Own ? " (own, item event)" : "")}");
        }
        else if (game.Is(p, Inbound.UserSkinColor))
        {
            var c = UserSkinColor.Read(p.Reader());   // CSceneStateGame::OnUserSkinColor (scenestategame.cpp:3239)
            var skin = c.Skin;
            if (c.ObjectId == selfObject && selfObject > 0)
            {
                if (Me?.User != null) Me.User.Skin = skin;
                PreviewOwnSkinColor(skin);
                OwnSkinColor?.Invoke();   // :3252-3257: only the own player raises the item event hub's slot 0
            }
            else
            {
                remote?.SetSkinColor(c.ObjectId, skin);
            }
            if (LiveCheck) GD.Print($"live: skin colour object {c.ObjectId}");
        }
        else if (game.Is(p, Inbound.BindItem))
        {
            var b = BindItem.Read(p.Reader(), Items.Get, Me.EquipByUid, game.Profile);   // CSceneStateGame::OnBindItem (scenestategame.cpp:8542)
            if (b.Found && !b.Worn) Items.Apply(new ItemMessage.Update(b.Uid, b.Item));   // the bag's item read again: the inventory redraws
            GD.Print($"live: bind item uid {b.Uid}{(b.Found ? (b.Worn ? " (worn)" : " (bag)") : " (unknown)")}");
        }
        else if (game.Is(p, Inbound.ItemScript))
        {
            if (ItemScriptCoupon.TryRead(p.Reader(), out int coupon)) { CashCouponSink?.Invoke(coupon); if (LiveCheck) GD.Print($"live: item script cash coupon {coupon}"); }
            // the open box dialogs read the same packet in their hook (vfunc_79): the gacha's mode 5, the Lullu box's mode 0
            else if (ItemScriptBoxResult.TryRead(p.Reader()) is { } box)
            {
                if (LiveCheck) GD.Print($"live: item script box mode {box.Mode}, {box.Items.Count} item(s){(box.Items.Count > 0 ? $", first {box.Items[0].ItemId} x{box.Items[0].Count} rank {box.Items[0].Rank}{(box.Items[0].Special ? " special" : "")}" : "")}");
                ItemScriptBoxResulted?.Invoke(box);
            }
            // and the treasure map dialog its subs 2 and 3 (vfunc_79 @0x140c55960)
            else if (ItemScriptTreasureMap.TryRead(p.Reader()) is { } map)
            {
                if (LiveCheck) GD.Print($"live: item script treasure map {map}");
                ItemScriptTreasureMapped?.Invoke(map);
            }
        }
        else if (game.Is(p, Inbound.ItemUse))
        {
            var n = ItemUseNotice.Read(p.Reader());   // CSceneStateGame::OnItemUse (scenestategame.cpp:8603)
            if (n.Mode == 4) ItemUseNotify(n.ItemId);
            if (n.MarksDialogDirty) GameMenuDirty?.Invoke();   // FindGameMenuDialog(0x4e28)->MarkDirty()
            if (n.NoticeStringId != 0)
                Ms2.Ui.Hud.MessageBoxQueue.ShowMessageBox(Ms2.Ui.Hud.MessageBoxData.Common(n.NoticeStringId), 0, null, "");   // FUN_140d73bc0(id, 0, 0, "")
            if (n.Codi is { } codi) ActiveCodiTab(codi);
            if (n.Beauty is { Type: not 0 } bq) BeautyRequested?.Invoke(bq);   // SendBeauty (:8692): the beauty dialog 0x4eee opens from this event and sends the open request (0x17) only when it opened (HudScene.Beauty, BeautyShopFlow.OpenFor)
            GD.Print($"live: item use mode {n.Mode}{(n.ItemId != 0 ? " item " + n.ItemId : "")}");
        }
        else if (game.Is(p, Inbound.ItemBox))
        {
            var n = ItemBoxResult.Read(p.Reader());   // CSceneStateGame::OnItemBox (scenestategame.cpp:8407)
            ItemBoxResulted?.Invoke(n);
            GD.Print($"live: item box {n.ItemId} opened {n.Opened} result {n.Result}");
        }
        else if (game.Is(p, Inbound.AppendMessageKillBoss))
        {
            var n = BossKillNotice.Read(p.Reader());   // UIMessengerBrowser::FUN_141a22ee0 (uimessenger.cpp:2983)
            BossKillNoticed?.Invoke(n);
            if (LiveCheck) GD.Print($"live: boss kill notice npc {n.NpcId} by {n.Killer}");
        }
        else if (game.Is(p, Inbound.AppendMessageAssistBonus))
        {
            var n = BossAssistNotice.Read(p.Reader());   // UIMessengerBrowser::FUN_141a22fc0 (uimessenger.cpp:2994)
            BossAssistNoticed?.Invoke(n);
            if (LiveCheck) GD.Print($"live: boss assist notice npc {n.NpcId}");
        }
        else if (game.Is(p, Inbound.ItemDropNotice))
        {
            var n = ItemDropNotice.Read(p.Reader());   // CSceneStateGame::OnItemDropNotice (scenestategame.cpp:8023)
            ItemDropNoticed?.Invoke(n);
            if (LiveCheck) GD.Print($"live: item drop notice item {n.ItemId} uid {n.Uid}");
        }
        else return false;
        return true;
    }

    /// <summary>Meso and tokens, small windows and games, texts, level up, field requests, cutscenes and cameras. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandlePurseAndGames(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.Meso))
        {
            var m = MesoUpdate.Read(p.Reader());
            long delta = Me.Apply(m);
            MarkQuestItemsDirty();   // OnMeso (scenestategame.cpp:7021)
            if (delta > 0 && selfObject > 0) BattleRecords.RecordMeso(CharacterId, delta);   // :7016, with a local player
            if (LiveCheck) GD.Print($"live: meso {m.Balance} ({delta:+#;-#;0}, kind {m.Kind})");
            MesoChanged?.Invoke(delta, m.Kind);
        }
        else if (game.Is(p, Inbound.Meret)) { var m = MeretUpdate.Read(p.Reader()); Me.Apply(m); MeretReceived?.Invoke(m); }
        else if (game.Is(p, Inbound.MeretUse)) MeretUseReceived?.Invoke(MeretUseUpdate.Read(p.Reader()));
        else if (game.Is(p, Inbound.CurrencyToken)) { var ct = CurrencyTokenUpdate.Read(p.Reader()); Me.Apply(ct); CurrencyTokenReceived?.Invoke(ct); }
        else if (game.Is(p, Inbound.PlaySystemSound)) SystemSoundReceived?.Invoke(SystemSound.Read(p.Reader()));
        else if (game.Is(p, Inbound.SmartPush)) SmartPushReceived?.Invoke(SmartPushMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.GlobalPortal)) GlobalPortalReceived?.Invoke(GlobalPortalPacket.Read(p.Reader()));   // no ExpectEnd: mode 1 leaves its event id unread, as the client
        else if (game.Is(p, Inbound.RecallScroll)) RecallScrollReceived?.Invoke(RecallScrollPacket.Read(p.Reader()));
        else if (game.Is(p, Inbound.UserConditionEvent)) OnUserConditionEvent(UserConditionEventPacket.Read(p.Reader()));
        else if (game.Is(p, Inbound.FittingDoll)) OnFittingDoll(FittingDollMessage.Read(p.Reader(), game.Profile, true));
        else if (game.Is(p, Inbound.BuddyEmote)) OnBuddyEmote(BuddyEmoteMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.BuddyBadge)) OnBuddyBadge(BuddyBadgeMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.PlayArcade)) OnPlayArcade(PlayArcadeMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.Mapleopoly)) OnMapleopoly(MapleopolyMessage.Read(p.Reader(), game.Profile));
        else if (game.Is(p, Inbound.CardReverseGame)) OnCardReverseGame(CardReverseMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.SpectateMushtopia)) OnSpectateMushtopia(SpectateMushtopiaMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.Ugd)) OnUgd(UgdReply.Read(p.Reader()));
        else if (game.Is(p, Inbound.NoticeDialog)) NoticeDialogReceived?.Invoke(NoticeDialogMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.NewsNotification)) NewsNotificationReceived?.Invoke(NewsNotification.Read(p.Reader()));
        else if (game.Is(p, Inbound.WebOpen))
        {
            var w = WebOpenMessage.Read(p.Reader());
            if (LiveCheck) GD.Print($"live: web open kind {w.Type} url {w.Url}");
            WebOpenReceived?.Invoke(w);
        }
        else if (game.Is(p, Inbound.UiText))
        {
            var t = UiText.Read(p.Reader());   // CSceneStateGame::FUN_141731190 (:7878): a recover number on the actor
            if (t.Grade >= 0)
            {
                var n = new Ms2.Ui.Hud.DamageNumber(t.ObjectId, t.Value, t.Grade, t.ObjectId);
                if (t.ObjectId == SelfObjectId)
                {
                    // vfunc_111 runs the show test too (uidamagetext.cpp:609-680): DisplayMyTakeRecovery gates the own +N
                    if (Ms2.Ui.Hud.DamageNumbers.ShowsOwnText(GameOptions.Current?.BattleOption ?? ownTextBattle, t, SelfObjectId))
                        DamageNumbered?.Invoke(n, null, null);
                }
                else remote?.ShowNumber(n);
            }
        }
        else if (game.Is(p, Inbound.AdventurerBar))
        {
            AdventurerBarCount = p.Reader().ReadInt();   // CSceneStateGame::OnAdventurerBar (scenestategame.cpp:4082): DAT_143ab2900
            AdventurerBarChanged?.Invoke();              // the game menu's FUN_141939620
            if (LiveCheck) GD.Print($"live: adventurer bar {AdventurerBarCount}");
        }
        else if (game.Is(p, Inbound.AdventureProtect))
        {
            AccountState = AdventureProtectPacket.Read(p.Reader()).State;   // CSceneStateGame::FUN_14173f7c0 (scenestategame.cpp:5371): DAT_143ab2943
            if (LiveCheck) GD.Print($"live: adventure protect state={AccountState}");
        }
        else if (game.Is(p, Inbound.LevelUp))
        {
            var l = LevelUp.Read(p.Reader());  // CSceneStateGame::OnLevelUp (scenestategame.cpp:9511)
            int selfOld = Me.User?.Level ?? 0;
            bool selfLevel = Me.Apply(l);
            int? oldLevel = selfLevel ? selfOld : remote?.LevelUp(l.ObjectId, l.Level);
            if (oldLevel is { } was && l.Raises(was))
            {
                InventoryButtonsDirty?.Invoke();   // :9534-9536 the inventory dialog (0x4e2d)'s UpdateButtonState
                GameMenuDirty?.Invoke();   // :9537-9539 FindGameMenuDialog(0x4e28)->MarkDirty()
                PlayPcEffect(l.ObjectId, selfLevel, LevelUpEffectKey);   // :9520-9540 EFFECT_LEVEL_UP on the PC or its ridee
            }
            if (selfLevel) OwnLevelChanged?.Invoke(selfOld, l.Level);   // :9541-9561, before status 6 and NotifyChangeMyLevel
            if (selfLevel) guide?.OnChangeMyLevel();   // NotifyChangeMyLevel (CGuideManager::OnChangeMyLevel)
            if (selfLevel) MarkQuestAvailableDirty();   // NotifyChangeMyLevel: CQuestManager::MarkLevelAndAvailableDirty (questmanager_2.cpp:727)
            if (selfLevel) AutoEquipOnLevelUp(l.Level);   // :9565 Unk_Inventory::FUN_140a66990(nLevel), before UpdateExp(3)
            if (selfLevel || LiveCheck) GD.Print($"live: level up object {l.ObjectId} level {l.Level}{(selfLevel ? " SELF" : "")}");
        }
        else if (game.Is(p, Inbound.SyncNumber))
        {
            syncNumber = SyncNumber.Read(p.Reader()).Number;
            player?.OnSyncNumber();
            GD.Print($"live: SyncNumber {syncNumber}");
        }
        else if (game.Is(p, Inbound.RequestFieldEnter))
        {
            OnRequestFieldEnter(RequestFieldEnter.Read(p.Reader()));
        }
        else if (game.Is(p, Inbound.Trigger))
            OnTrigger(p.Body);
        else if (game.Is(p, Inbound.Cinematic))
        {
            var cine = CinematicPacket.Read(p.Reader());
            if (LogPackets) GD.Print($"live: cinematic {cine}");
            Cinematic.Apply(cine);      // the HUD's pane (UICutSceneCinematic) runs the movie calls
        }
        else if (game.Is(p, Inbound.CameraInterpolation))
            OnCameraInterpolation(CameraInterpolation.Read(p.Reader()));
        else if (game.Is(p, Inbound.LocalCamera))
            OnLocalCamera(LocalCamera.Read(p.Reader()));
        else return false;
        return true;
    }

    /// <summary>Portals, npc talk, shops, the item work windows and quests. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleShopsAndQuests(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.UserMoveByPortal))
        {
            var m = UserMoveByPortal.Read(p.Reader());
            if (LiveCheck) GD.Print($"live: MoveByPortal object {m.ObjectId} pos {m.Position} rot {m.Rotation} portal {m.IsPortal}");
            if (m.ObjectId == selfObject) { ServerMoves++; autoInteraction?.Cancel(); InteractObjects?.CancelCast(); player?.LeaveHomemade(); ReleasePc.Clear(); ClearQuestUserFind(); player?.ServerMoveByPortal(new Vector3(m.Position.X, m.Position.Y, m.Position.Z), m.Rotation.Z, m.IsPortal); }
        }
        else if (game.Is(p, Inbound.NpcTalk))
        {
            var t = NpcTalkMessage.Read(p.Reader(), game.Profile);   // UITalkManager::OnTalkPacket (uitalkcinematic.cpp:971)
            GD.Print($"live: npc talk {t}");
            NpcTalkReceived?.Invoke(t);
        }
        else if (game.Is(p, Inbound.Beauty))
        {
            BeautyPacketReceived?.Invoke(p.Body);
        }
        else if (game.Is(p, Inbound.Shop))
        {
            var sp = ShopPacket.Read(p.Reader(), game.Profile);   // UIShopDialog::OnShopPacket (uishopdialog.cpp:1524)
            if (LiveCheck) GD.Print($"live: shop cmd {sp.Command}" + (sp.Error != null ? $" error {sp.Error.Error} for cmd {sp.Error.Command} value {sp.Error.Value}" : ""));
            ShopReceived?.Invoke(sp);
        }
        else if (game.Is(p, Inbound.MeretMarket))
        {
            var mm = MeretMarketPacket.Read(p.Reader(), game.Profile);
            if (mm != null)
            {
                GD.Print($"live: merat market buy mode 0x{mm.Mode:x}");
                MeretMarketReceived?.Invoke(mm);
            }
            else
            {
                // the other modes of CMeratMarketMan::OnMeretMarket (meratmarketman.cpp:338): decoded and kept for the market's later port
                // a body that does not read goes to Handle's catch: counted in PacketFaults and warned with its reader
                var mr = p.Reader();
                var mb = MeretMarketBrowse.Read(mr, game.Profile, Items.Get);
                if (mb.Known) { MeretMarketLast[mb.Mode] = mb; MeratHeld.Apply(mb); MeretMarketBrowseReceived?.Invoke(mb); }
                GD.Print($"live: merat market mode 0x{mb.Mode:x2}" + (mb.Known ? $", {mb.Products.Count} products" : ", not read") + $", {mr.Available} unread bytes");
            }
        }
        else if (game.Is(p, Inbound.ItemMerge))
        {
            var mr = p.Reader();
            var im = ItemMergePacket.Read(mr, game.Profile);   // CSceneStateGame::OnItemFusion (scenestategame.cpp:5906)
            GD.Print($"live: item merge mode {im.Mode}");
            ItemMergeReceived?.Invoke(im, mr);
        }
        else if (game.Is(p, Inbound.PetSkinBadge))
        {
            var pb = Ms2.Net.Packets.PetSkinBadge.Read(p.Reader());   // UIPetExtractionScrollDialog::vfunc_79 (@0x140e712e0)
            GD.Print($"live: pet skin badge result {pb.Result}");
            PetSkinBadgeReceived?.Invoke(pb);
        }
        else if (game.Is(p, Inbound.ChangeAttributes))
        {
            var cr = p.Reader();
            var ca = ChangeAttributesPacket.Read(cr, GameProfile);   // UIItemRemakeOptionDialog::vfunc_79 (KMS @0x14129daa0, GMS2 @0x1409eaaf0)
            GD.Print($"live: change attributes kind {ca.Kind}");
            ChangeAttributesReceived?.Invoke(ca, cr);
        }
        else if (game.Is(p, Inbound.ChangeAttributesScroll))
        {
            var sr = p.Reader();
            var cs = ChangeAttributesScrollPacket.Read(sr);   // UIItemRemakeScrollDialog::FUN_140f59230 (@0x140f59230)
            GD.Print($"live: change attributes scroll type {cs.Type}");
            ChangeAttributesScrollReceived?.Invoke(cs, sr);
        }
        else if (game.Is(p, Inbound.ItemSocketScroll))
        {
            var sr = p.Reader();
            var ss = ItemSocketScrollPacket.Read(sr);   // UIItemSocketScrollDialog::OnItemSocketScrollPacket (@0x140f64a20)
            GD.Print($"live: item socket scroll type {ss.Type}");
            ItemSocketScrollReceived?.Invoke(ss, sr);
        }
        else if (game.Is(p, Inbound.ItemSocketSystem))
        {
            var ys = ItemSocketSystemPacket.Read(p.Reader(), GameProfile);   // CSceneStateGame::OnItemSocketSystem (@0x14173f550) + UIItemSocketSystemDialog (@0x140f69b50)
            GD.Print($"live: item socket system op {ys.Op}");
            ApplySocketGem(ys);
            ItemSocketSystemReceived?.Invoke(ys);
        }
        else if (game.Is(p, Inbound.ItemRepackage))
        {
            var rr = p.Reader();
            var rp = ItemRepackPacket.Read(rr);   // UIItemRePackingScrollDialog::OnRePackingScrollPacket (@0x140f62020)
            GD.Print($"live: item repack type {rp.Type}");
            ItemRepackReceived?.Invoke(rp, rr);
        }
        else if (game.Is(p, Inbound.ItemExchange))
        {
            var xp = ItemExchangePacket.Read(p.Reader());   // UIItemExchangeScrollDialog::vfunc_79 (@0x140f51360)
            GD.Print($"live: item exchange kind {xp.Kind}");
            ItemExchangeReceived?.Invoke(xp);
        }
        else if (game.Is(p, Inbound.GlamourAnvil))
        {
            var ep = ItemExtractionPacket.Read(p.Reader());   // UIItemExtractionScrollDialog::vfunc_79 (@0x140e4a010)
            GD.Print($"live: item extraction result {ep.Result}");
            ItemExtractionReceived?.Invoke(ep);
        }
        else if (game.Is(p, Inbound.TransferEnchant))
        {
            GD.Print("live: transfer enchant result");   // UIItemEnchantTransformDialog::vfunc_79: no body read
            TransferEnchantReceived?.Invoke();
        }
        else if (game.Is(p, Inbound.LimitBreak))
        {
            var lr = p.Reader();
            var lp = LimitBreakPacket.Read(lr, game.Profile);   // CSceneStateGame::OnLimitBreak (@0x14173f1a0, scenestategame.cpp:6859)
            GD.Print($"live: limit break mode {lp.Mode}");
            LimitBreakReceived?.Invoke(lp, lr);
        }
        else if (game.Is(p, Inbound.ItemDismantle))
        {
            var idp = ItemDismantlePacket.Read(p.Reader());   // CItemBreakManager::OnItemDismantlePacket (itembreakmanager.cpp:373)
            GD.Print($"live: item dismantle mode {idp.Mode}");
            ItemDismantleReceived?.Invoke(idp);
        }
        else if (game.Is(p, Inbound.SystemShop))
        {
            var ss = SystemShopPacket.Read(p.Reader());   // CSceneStateGame::OnSystemShop (scenestategame.cpp:7928)
            GD.Print($"live: system shop type {ss.Type} ok {ss.Ok}");
            SystemShopReceived?.Invoke(ss);
        }
        else if (game.Is(p, Inbound.Quest))
        {
            var q = ReadQuest(p);
            bool known = GuideQuests.KnownBefore(Quests, q);   // RemoveQuest's early return on an unknown quest
            // the quest listeners' vfunc_o10_3 lookup (questmanager_2.cpp:990-1090): modes 3, 4, 6 and 7 call them only for a quest the book had
            bool had = q switch { QuestMessage.Complete done => Quests.Get(done.Id) != null, QuestMessage.Update upd => Quests.Get(upd.Id) != null, _ => known };
            Quests.Apply(q);
            RecountAfterQuestMessage(q);
            if (q is QuestMessage.SummonPortal summon) { portalSummon.Set(summon.TargetObject, summon.RequestTick); SpawnQuestSummonPortalEffect(summon.TargetObject); }   // mode 0x12 spawns before its guide trigger
            GuideOnQuest(q, known);
            QuestReceived?.Invoke(q, had);
            if (LiveCheck) GD.Print($"live: quest {q.GetType().Name} ({Quests.All.Count} quests)");
        }
        else return false;
        return true;
    }

    /// <summary>Parties, group chat, the inventories, worn items, notices and npc rides. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandlePartyAndItems(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.Party))
        {
            var m = PartyMessage.Read(p.Reader(), game.Profile);   // CPartyManager::OnParty (partymanager.cpp:447); the decoded modes end with ExpectEnd
            Party.Apply(m, CharacterId, PartyWindowOpen());
            if (m is PartyExpireTimer expire) Me.SetDungeonExpire(expire.Value);   // FUN_14162ee10 (partymanager.cpp:1349)
            remote?.RefreshPartyOpacity();
            if (m is PartyInvite invite         // OnPartyInvite (partymanager.cpp:968); no PvP state yet, so no PvP point
                && Ms2.Ui.Hud.PartyInviteBox.OnInvite(invite, GameOptions.AccountCommunity.DisablePartyRequest, false, AnswerPartyInvite, Ms2Godot.Ui.StreamerView.ShownName) != null)
                TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.PartyInvite, invite.PartyName);
            if (LiveCheck) GD.Print($"live: party {m.GetType().Name} ({Party.Members.Count} members)");
        }
        else if (game.Is(p, Inbound.PartySearch))
        {
            var m = PartySearchMessage.Read(p.Reader());   // CPartyManager::OnMatchParty: the listing's register, remove, results and errors
            Party.Apply(m);
            GD.Print($"live: party search {m.GetType().Name}");
        }
        else if (game.Is(p, Inbound.GroupChat))
        {
            var m = GroupChatMessage.Read(p.Reader(), game.Profile);   // CGroupChatManager::OnGroupChat (@0x14137f2f0, groupchatmanager.cpp:577)
            GroupChats.Apply(m);
            groupChatPackets++;
            if (LiveCheck) GD.Print($"live: group chat {m.GetType().Name} ({GroupChats.ChatCount} chats)");
        }
        else if (game.Is(p, Inbound.ItemInventory))
        {
            ApplyItems(p);
            if (LiveCheck) GD.Print($"live: item packet ({Items.All.Count} items)");
        }
        else if (game.Is(p, Inbound.ItemLock))
        {
            try
            {
                LockBook.Find = Items.Get;
                LockBook.StoreItem = i => Items.Apply(new ItemMessage.Update(i.Uid, i));
                var m = ItemLockMessage.Read(p.Reader(), Items.Get, game.Profile);   // CItemLockManager::OnItemLock (itemlockmanager.cpp)
                LockBook.Apply(m);
                GD.Print($"live: item lock {m.GetType().Name}");
            }
            catch (Exception e) { GD.PushWarning($"live: item lock packet: {e.Message}"); }
        }
        else if (game.Is(p, Inbound.ItemEnchant))
        {
            try
            {
                EnchantBook.Send = SendEnchant;
                EnchantBook.StoreItem = StoreEnchantedItem;
                // CSceneStateGame::OnItemEnchant (scenestategame.cpp:6101): the result's item is FUN_1419be700's, bag or worn
                var m = ItemEnchantMessage.Read(p.Reader(), uid => Me.HeldByUid(Items.Get, uid), game.Profile);
                EnchantBook.Apply(m);
                GD.Print($"live: item enchant {m.GetType().Name}");
            }
            catch (Exception e) { GD.PushWarning($"live: item enchant packet: {e.Message}"); }
        }
        else if (game.Is(p, Inbound.EnchantScroll))
        {
            try
            {
                ScrollBook.Send = SendEnchant;
                ScrollBook.Find = Items.Get;
                ScrollBook.StoreItem = i => Items.Apply(new ItemMessage.Update(i.Uid, i));
                var m = EnchantScrollMessage.Read(p.Reader(), ScrollBook.Context, game.Profile);   // CSceneStateGame::OnEnchantScroll (scenestategame.cpp:8081)
                ScrollBook.Apply(m);
                GD.Print($"live: enchant scroll {m.GetType().Name}");
            }
            catch (Exception e) { GD.PushWarning($"live: enchant scroll packet: {e.Message}"); }
        }
        else if (game.Is(p, Inbound.PetInventory))
        {
            try { OnPetInventory(p); }
            catch (Exception e) { GD.PushWarning($"live: pet inventory packet: {e.Message}"); }
        }
        else if (game.Is(p, Inbound.StorageInventory))
        {
            try
            {
                var m = StorageMessage.Read(p.Reader(), Storage.Id, game.Profile);   // CStore::Dispatch (store.cpp, 0x140de3480)
                Storage.Apply(m);
                GD.Print($"live: storage {m.GetType().Name} ({Storage.Count} items)");
            }
            catch (Exception e) { GD.PushWarning($"live: storage packet: {e.Message}"); }
        }
        else if (game.Is(p, Inbound.ItemPutOn))
        {
            var o = ItemPutOn.Read(p.Reader(), game.Profile);        // CSceneStateGame::OnItemPutOn (scenestategame.cpp:3080); display only, no c2s answer
            if (ItemDataOf(o.Item.Id) is { StandIn: true } unlisted) unlisted.SkinType = o.Kind == 1 ? 1 : 0;   // only the put-on kind tells its layer
            bool ownEquipment = Me.Apply(o, WornLayer, ItemExists);
            if (ownEquipment) RedressOwn();
            else if (o.ObjectId != selfObject) remote?.PutOn(o, WornLayer, ItemExists);
            // MyPC::vfunc_127 (mypc.cpp:4883-4892): a put-on item with an ItemPreset tells UIInventoryDialog::vfunc_26, the pose
            if (ownEquipment && ItemDataOf(o.Item.Id) is { ItemPreset: not 0 } putOn) player?.OwnEquipPose(putOn.EquipSubtype);
            if (LiveCheck) GD.Print($"live: item put on {o.Item.Id} uid {o.Item.Uid} slot {o.Item.Slot} kind {o.Kind} by {o.ObjectId}{(ownEquipment ? " (own equipment)" : "")}");
        }
        else if (game.Is(p, Inbound.ItemPutOff))
        {
            var o = ItemPutOff.Read(p.Reader());       // CSceneStateGame::OnItemPutOff (scenestategame.cpp:3144)
            bool ownEquipment = Me.Apply(o, WornLayer);
            if (ownEquipment) RedressOwn();
            else if (o.ObjectId != selfObject) remote?.PutOff(o, WornLayer);
            if (LiveCheck) GD.Print($"live: item put off uid {o.ItemUid} by {o.ObjectId}{(ownEquipment ? " (own equipment)" : "")}");
        }
        else if (game.Is(p, Inbound.ItemSkinPutOn)) OnSkinPutOn(ItemSkinPutOn.Read(p.Reader(), game.Profile));      // CSceneStateGame::OnItemSkinPutOn (scenestategame.cpp:3167)
        else if (game.Is(p, Inbound.ItemSkinPutOff)) OnSkinPutOff(ItemSkinPutOff.Read(p.Reader()));                 // CSceneStateGame::OnItemSkinPutOff (:3196)
        else if (game.Is(p, Inbound.Wardrobe)) OnWardrobe(WardrobeMessage.Read(p.Reader()));                         // UIClosetDialog::OnPacket
        else if (game.Is(p, Inbound.Notice))
        {
            var n = NoticeMessage.Read(p.Reader());     // CSceneStateGame::OnNotice (scenestategame.cpp:9216); no ExpectEnd: the client ignores trailing bytes
            if (Notice != null) Notice(n);
            else if (n.IsEntryBox) entryNotices.Add(n);   // the entry's packets before a HUD exists
            if (LiveCheck) GD.Print($"live: notice kind {n.Kind} flags 0x{n.Flags:x} text kind {n.Text.Kind}{(n.Text.Formatted ? $" id {n.Text.Id} args {n.Text.Args.Length}" : $" \"{n.Text.Text}\"")}");
        }
        else if (game.Is(p, Inbound.FollowNpc))
        {
            var f = FollowNpc.Read(p.Reader());         // CSceneStateGame::OnFollowNpc (scenestategame.cpp:5862-5869): no local player, nothing
            if (remote != null && IsInstanceValid(remote)) remote.CatchUp(f.NpcId, npc: true);   // the dummy npc's FieldAddNpc came just before
            if (player != null && IsInstanceValid(player))
            {
                player.FindNpc = id => remote != null && IsInstanceValid(remote) ? remote.FollowPoseOf(id) : null;
                player.EnterTriggerFollowNpc(f.NpcId);
            }
            if (LiveCheck) GD.Print($"live: follow npc {f.NpcId}: state {player?.State}{(player?.FollowedNpc == f.NpcId ? " (following)" : "")}");
        }
        else if (game.Is(p, Inbound.NpcNotice))
        {
            var n = NpcNotice.Read(p.Reader());         // CSceneStateGame::OnNpcNotice (scenestategame.cpp:9145-9215)
            string applied;
            switch (n.Mode)
            {
                case NpcNotice.OwnerEffect:
                    applied = remote != null && remote.SetOwnerEffect(n.ObjectId, n.Model) ? $"owner effect {n.Model} on npc {n.ObjectId}" : $"no npc {n.ObjectId}";
                    break;
                case NpcNotice.NpcScript:
                    // CNpc::FUN_1410951d0 (unit_14108e1e0_npcactorandvibrate.cpp:1608-1613): the npc's model changes to the named
                    // kfm (ChangeModel)
                    applied = remote != null && remote.ChangeNpcModel(n.ObjectId, n.Script) ? $"npc {n.ObjectId} model {n.Script}" : $"no npc {n.ObjectId}";
                    break;
                case NpcNotice.Announce or NpcNotice.SidePopup:
                    applied = NpcNoticeReceived != null ? "shown" : "no HUD";
                    NpcNoticeReceived?.Invoke(n);
                    break;
                default: applied = "nothing"; break;
            }
            if (LiveCheck) GD.Print($"live: npc notice mode {n.Mode}: {applied}{(n.Mode == NpcNotice.SidePopup ? $" kind {n.Kind} npc {n.NpcId} icon {n.Icon}" : "")}");
        }
        else if (game.Is(p, Inbound.NpcRide))
        {
            var n = Ms2.Net.Packets.NpcRide.Read(p.Reader());   // CSceneStateGame::OnNpcRide (scenestategame.cpp:4871-4877)
            bool found = remote != null && IsInstanceValid(remote) && remote.NpcRide(n);
            if (LiveCheck) GD.Print($"live: npc ride {n.ObjectId} mode {n.Mode}{(n.Mode == 0 ? $" damage {n.AccumulatedDamage}" : n.Mode == 1 ? $" owner {n.Owner}" : "")}{(found ? "" : " (no npc)")}");
        }
        else return false;
        return true;
    }

    /// <summary>Task and value notices, chat, taxi, the users' states, death and revival. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleChatAndStates(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.TaskEvent))
            OnTaskEvent(TaskEventMessage.Read(p.Reader()));   // CSceneStateGame::FUN_141736240 (scenestategame.cpp:1890)
        else if (game.Is(p, Inbound.Payback))
            OnPayback(PaybackMessage.Read(p.Reader()));   // PaybackManagerClient::OnPaybackPacket (networkservice.cpp:717)
        else if (game.Is(p, Inbound.WaterGunSkill))
            OnWaterGunSkill(WaterGunSkillMessage.Read(p.Reader()));   // CSceneStateGame::OnWaterGunSkill (scenestategame.cpp:1967)
        else if (game.Is(p, Inbound.SyncValue))
        {
            if (game.Profile.IsGms2) OnSyncValue(SyncValueMessage.Read(p.Reader()));   // the Korean handler is empty (@0x14173ddf0)
        }
        else if (game.Is(p, Inbound.NpcSkillSpread) || game.Is(p, Inbound.ItemOptionSimulator))
        {
            // the client reads both for its debug tools only and shows the player nothing: FUN_141720c60 (scenestategame.cpp:7677,
            // a debug range shape) and OnItemOptionSimulator (:4937); known, so no unknown packet line
        }
        else if (game.Is(p, Inbound.DynamicBanword))
        {
            BanWords.Apply(DynamicBanwordMessage.Read(p.Reader()));   // CDynamicBanWordManager::Read (@0x14034a2c0)
            if (LiveCheck) GD.Print($"live: ban word list version {BanWords.Version}, {BanWords.Count} word(s)");
        }
        else if (game.Is(p, Inbound.TermTag))
        {
            var t = Ms2.Net.Packets.TermTagMessage.Read(p.Reader());   // TermTagManagerCli::OnPacket (@0x140ad5f00)
            Ms2.Net.Packets.TermTagStore.Instance.Apply(t);
            if (LiveCheck) GD.Print($"live: term tag mode {t.Mode}: {t.Finished.Count} finished, {t.Running.Count} running (now {Ms2.Net.Packets.TermTagStore.Instance.RunningCount} running)");
        }
        else if (game.Is(p, Inbound.Insignia))
        {
            var n = Nametag.Read(p.Reader());           // CSceneStateGame::OnNametag (scenestategame.cpp:7314-7331)
            bool ownTag = Me.Apply(n);
            bool tagged = !ownTag && remote != null && remote.SetSymbol(n.ObjectId, n.Symbol, n.Shown);
            if (LiveCheck) GD.Print($"live: name tag symbol {n.Symbol} shown {n.Shown} on {n.ObjectId}{(ownTag ? " (own)" : tagged ? $" (tag shows {remote.ShownSymbol(n.ObjectId)})" : " (not here)")}");
        }
        else if (game.Is(p, Inbound.UserChat))
        {
            var r = p.Reader();
            var c = ChatMessage.Read(r);                // UIMessengerBrowser::vfunc_84 (uimessenger.cpp:2829); no ExpectEnd: the client ignores trailing bytes
            UserChat?.Invoke(c, () => WeddingChatHall.Read(r));
            if (LiveCheck) GD.Print($"live: chat type 0x{c.Type:x} from {c.Name}{(c.Common ? $" common {c.CommonId}" : "")} text {c.Text}");
        }
        else if (game.Is(p, Inbound.UserChatItemLink))
        {
            var links = ChatItemLinks.Read(p.Reader(), game.Profile);  // UIMessengerBrowser::vfunc_85 (uimessenger.cpp:2963); no ExpectEnd: the client ignores trailing bytes
            UserChatItemLink?.Invoke(links);
            if (LiveCheck) GD.Print($"live: chat item links {links.Items.Count}");
        }
        else if (game.Is(p, Inbound.MessengerBrowserStamp))
        {
            var stamp = MessengerBrowserStamp.Read(p.Reader());   // CSceneStateGame::OnMessengerBrowserStamp (scenestategame.cpp:6842)
            MessengerBrowserStamped?.Invoke(stamp);
            if (LiveCheck) GD.Print($"live: messenger browser hides [{string.Join(",", stamp.HiddenTypes)}]");
        }
        else if (game.Is(p, Inbound.GmCommand))
        {
            var g = GmCommand.Read(p.Reader(), PopupTextFeature());   // CSceneStateGame::OnGmCommand (scenestategame.cpp:5159); no ExpectEnd: the client ignores trailing bytes
            GmCommands++;
#if MS2_TESTHOOKS
            if (CommunitySteps) LastGmCommand = g.ToString();
#endif
            if (LiveCheck) GD.Print($"live: gm command {g}");
            if (g.IsPopupText) GmPopupText?.Invoke(g);
        }
        else if (game.Is(p, Inbound.BadgeEquip))
        {
            var b = BadgeEquipMessage.Read(p.Reader(), game.Profile);     // CSceneStateGame::OnBadgeEquip (scenestategame.cpp:11006); no ExpectEnd: the client ignores trailing bytes
            bool ownGems = Me.Apply(b, ItemExists);
            if (b.Mode == 4) GemEquipError?.Invoke(b.Error);
            else if (b.Mode == 1 || (b.Mode == 0 && b.Item != null && (ItemExists?.Invoke(b.Item.Id) ?? true))) BadgeEquipped?.Invoke(b);   // mode 0: FUN_140523c40 (:11017)
            if (LiveCheck) GD.Print($"live: badge equip mode {b.Mode} by {b.ObjectId}{(b.Mode == 4 ? $" error {b.Error}" : "")}{(ownGems ? " (own gems)" : "")}");
        }
        else if (game.Is(p, Inbound.Taxi))
        {
            var t = Ms2.Net.Packets.TaxiFound.Read(p.Reader());   // CSceneStateGame::OnTaxi (scenestategame.cpp:7902): the ids join DAT_143ab3078
            if (t.Fields.Length > 0)                            // the client returns on an empty list
            {
                StubHudData.Instance.FoundTaxis.UnionWith(t.Fields);
                TaxiFound?.Invoke(t);
                autoFind?.OnTaxiFound();   // OnTaxi's last call, FUN_1409f1970 (scenestategame.cpp:7923)
            }
            GD.Print($"live: taxi found {string.Join(",", t.Fields)} open {t.Open}");
        }
        else if (game.Is(p, Inbound.UserState))
        {
            var u = UserState.Read(p.Reader());     // OnUserState (scenestategame.cpp:5758): the state, then state 12 runs PC::vfunc_137
            bool letIn = u.ObjectId == selfObject && !Me.DeathOnlyStates;   // PC::vfunc_124 (pc.cpp:1199)
            Me.ApplyUserState(u.ObjectId, u.State);
            if (u.ObjectId == selfObject) EndTaxiCall();    // any state set on the own player leaves StateTaxiCall (ChangeState, vfunc_5)
            bool died = u.ObjectId == selfObject && u.State == 12 && Me.Dead;  // the dead branch runs each time, not only on the flip
            // every state goes through vfunc_59, so ride, rope, climb and ladder from the server let go of the held item too
            if (u.ObjectId == selfObject) HeldItem.UserState(u.State, Send);
            if (died)
            {
                GD.Print($"live: own player dead (state {u.State})");
                guide?.QueueOccurrence(GuideOccurrence.Dead, 0);   // MyPC::vfunc_137 when dead (mypc.cpp:1350)
            }
            // the body follows the state vfunc_59(state) left (scenestategame.cpp:5766, gated by PC::vfunc_124): state 12 enters
            // StateDead with or without the dead flag (StateDead::vfunc_4, statedead.cpp:152), 0x18 StateRevival, and another
            // state let in leaves them
            if (u.ObjectId == selfObject && player != null && IsInstanceValid(player))
            {
                SyncDeadFlag();
                if (Me.State == 0xc) OwnDeathState();
                else if (Me.State == 0x18) player.EnterRevival();
                else
                {
                    player.LeaveDeath();
                    // the class's enter with no data on the body (Ms2.Ui.OwnStateExit.BodyEntryOf)
                    // riding, the state went to the ridee (pcbase.cpp:1107-1110), which takes only its own ids
                    // (ridee.cpp:365-374): the mount, the one body here, enters those and keeps its state otherwise
                    if (letIn && u.State is not (0xc or 0x18) && !player.RideeRefuses(u.State))
                    {
                        var entry = Ms2.Ui.OwnStateExit.BodyEntryOf(u.State);
                        player.EnterServerState(entry);
                        // StateLadder / StateRope with nothing in reach enter StateIdle (vfunc_59(1), stateladder.cpp:198-201,
                        // statemanager.cpp:1257-1260), also when the body already stands
                        if (entry is Ms2.Ui.BodyEntry.Ladder or Ms2.Ui.BodyEntry.Rope && player.State is not (Player.MoveState.Ladder or Player.MoveState.Rope)
                            && Me.LeaveServerState(u.State))
                            if (LiveCheck) GD.Print($"live: server state 0x{u.State:x} found nothing in reach and enters StateIdle");
                    }
                }
            }
        }
        else if (game.Is(p, Inbound.DeadUser))
        {
            var d = DeadUser.Read(p.Reader());      // OnDeadUser (scenestategame.cpp:6532)
            Me.Die(d.ObjectId, d.Flag);
            if (d.ObjectId == selfObject) EndTaxiCall();
            if (d.ObjectId == selfObject && Me.Dead)        // the dead branch runs each time, not only on the flip
            {
                GD.Print("live: own player dead");
                guide?.QueueOccurrence(GuideOccurrence.Dead, 0);   // MyPC::vfunc_137 when dead (mypc.cpp:1349)
            }
            // MyPC::vfunc_137 (mypc.cpp:1346-1348): IsDead -> vfunc_59(0xc), StateDead::vfunc_4 (statedead.cpp:152)
            if (d.ObjectId == selfObject && Me.Dead) { ClearQuestUserFind(); HeldItem.EnterState(HeldItemState.Dead, Send); OwnDeathState(); }
        }
        else if (game.Is(p, Inbound.Revival))
        {
            var v = Revival.Read(p.Reader());       // OnRevival (scenestategame.cpp:7387)
            bool revived = Me.Revive(v.ObjectId, v.Flag);
            // MyPC's vfunc_59(0x18) (scenestategame.cpp:7400), run for the own actor whatever the flag: StateRevival on the body
            if (v.ObjectId == selfObject && player != null && IsInstanceValid(player)) { SyncDeadFlag(); player.EnterRevival(); }
            if (v.ObjectId == selfObject) { ReleasePc.Clear(); OwnRevivalStopsObserving?.Invoke(); }   // MyPC::StopObserving (scenestategame.cpp:7402)
            if (revived)
            {
                GD.Print("live: own player revived");
                guide?.QueueOccurrence(GuideOccurrence.Dead, 0);   // OnRevival of the own player (scenestategame.cpp:7405)
            }
            // OnRevival (scenestategame.cpp:7413): any revived PC's FUN_141661370(1, UserRevivalInvincibleTick, 100000004)
            // (the other players' through the field tracker's UserRevivalEvent, RemoteLayer)
            if (v.ObjectId == selfObject && selfObject >= 0) StartInvincible(Ms2.Ui.Hud.InvincibleBlink.RevivalTimer);
        }
        else if (game.Is(p, Inbound.RevivalConfirm))
        {
            var c = RevivalConfirm.Read(p.Reader());    // OnRevivalConfirm (scenestategame.cpp:7356)
            var (effect, guideTrigger) = Me.ApplyRevivalConfirm(c);
            if (effect) PlayOwnCommonEffect(RevivalPenaltyEndKey);     // InsertEffect of CommonResource +0x358 at the own PC
            if (guideTrigger) guide?.AddTrigger(GuideTrigger.RevivalPanelty, 0, 0);
            GD.Print($"live: revival confirm object {c.ObjectId} end tick {c.EndTick} count {c.Count}: effect {effect} guide {guideTrigger}");
        }
        else if (game.Is(p, Inbound.StateConsumeEp))
        {
            long ep = Me.Apply(StateConsumeEp.Read(p.Reader()));   // OnStateConsumeEp (scenestategame.cpp:5799): absolute EP
            StubHudData.Instance.EpCurrent = (int)ep;
        }
        else if (game.Is(p, Inbound.StateFallDamage))
        {
            var fall = StateFallDamage.Read(p.Reader());
            int g = Me.ApplyFallDamage(fall);    // OnStateFallDamage (scenestategame.cpp:5815)
            if (g == -1 && player != null && IsInstanceValid(player)) player.EnterFallDamage();   // the own PC not dead: vfunc_59(0x1f)
            if (LiveCheck) GD.Print($"live: fall damage object {fall.ObjectId} amount {fall.Amount}, guide value {g}");
            if (g != 0) guide?.AddTrigger(GuideTrigger.FallDamage, g, 0);
            if (Me.FallDamageVoice(fall, player != null && IsInstanceValid(player) && player.Mount != null) is { } voice)
                PlayOwnCommonEffect(voice);
        }
        else return false;
        return true;
    }

    /// <summary>Character info, ranks, contents games, the home and its maids, tombstones, rides, dungeon counts. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleHomeAndRide(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.CharacterInfo))
        {
            // UIPCInfoDialog::vfunc_79 (uipcinfodialog.cpp:505): the answer to the CharacterInfo request for the character window
            var answer = CharacterInfoAnswer.Read(p.Reader(), game.Profile);
            CharacterInfoReceived?.Invoke(answer);
        }
        else if (game.Is(p, Inbound.RecallUser)) OnRecallUser(RecallUserPacket.Read(p.Reader()));   // OnRecallUser (scenestategame.cpp:4733): no ExpectEnd, the client reads no further
        else if (game.Is(p, Inbound.Rank)) OnRank(Ms2.Net.Packets.RankLists.Read(p.Reader()));   // CRankViewer::OnPacket (rankugcmarketbuy.cpp:258)
        else if (game.Is(p, Inbound.HideAndSeek)) OnHideAndSeek(Ms2.Net.Packets.HideAndSeekMessage.Read(p.Reader(), game.Profile));   // CSceneStateGame::OnHideAndSeek (scenestategame.cpp:5208)
        else if (game.Is(p, Inbound.FieldWar)) OnFieldWar(Ms2.Net.Packets.FieldWarMessage.Read(p.Reader()));   // CSceneStateGame::OnFieldWar (scenestategame.cpp:9102)
        else if (game.Is(p, Inbound.WorldChampion)) OnWorldChampion(Ms2.Net.Packets.WorldChampionMessage.Read(p.Reader()));   // UIWorldChampionRewardDialog::OnPacket (uiworldchampionrewarddialog.cpp:243)
        else if (game.Is(p, Inbound.QuizEvent)) OnQuizEvent(Ms2.Net.Packets.QuizEventMessage.Read(p.Reader()));   // CSceneStateGame::OnQuizEvent (scenestategame.cpp:4379)
        else if (game.Is(p, Inbound.Microgame)) OnMicrogame(Ms2.Net.Packets.MicrogameMessage.Read(p.Reader(), CoupleDanceValue.Get()?.MaxRound ?? 0));   // OnMicrogamePacket (microgamemanagercli.cpp @0x140b73cc0)
        else if (game.Is(p, Inbound.HomeInvite)) OnHomeInvite(HomeInvitePacket.Read(p.Reader()));      // OnHomeInvite (scenestategame.cpp:6591): no ExpectEnd
        else if (game.Is(p, Inbound.PlayerHost))   // FUN_14173b5a0 (scenestategame.cpp:5086, modes 0-5, no ExpectEnd); modes 6, 7 go to
        {                                          // UIItemBillBoardDialog::OnBillboardPacket @0x140c32020, which the dialog registers for its life
            var host = PlayerHostPacket.Read(p.Reader());
            if (host is PlayerHostPacket.Other { Mode: 6 or 7 }) OnPlayerHost(p); else OnPlayerHost(host);
        }
        else if (game.Is(p, Inbound.HomeAction)) OnHomeAction(HomeActionPacket.Read(p.Reader()));      // OnHomeAction (scenestategame.cpp:8321): no ExpectEnd
        else if (game.Is(p, Inbound.FieldMaid)) OnFieldMaid(FieldMaidPacket.Read(p.Reader()));          // OnFieldMaid (scenestategame.cpp:1714)
        else if (game.Is(p, Inbound.UserMaid)) OnUserMaid(UserMaidPacket.Read(p.Reader()));             // OnUserMaid (scenestategame.cpp:1717)
        else if (game.Is(p, Inbound.MaidCraftItem)) OnMaidCraftItem(MaidCraftItemPacket.Read(p.Reader())); // CManufactureManager (networkservice.cpp:693)
        else if (game.Is(p, Inbound.HomeBlock)) OnHomeBlock(HomeBlockPacket.Read(p.Reader()));         // OnHomeBlock (scenestategame.cpp:5437): no ExpectEnd
        else if (game.Is(p, Inbound.AdminBlock)) OnAdminBlock(AdminBlockPacket.Read(p.Reader()));      // OnAdminBlock (scenestategame.cpp:3707): no ExpectEnd
        else if (game.Is(p, Inbound.ShutdownNotice)) OnShutdownNotice(ShutdownNoticePacket.Read(p.Reader()));   // GetClientPlatform()'s handler (networkservice.cpp:695): no ExpectEnd
        else if (game.Is(p, Inbound.Tombstone))
        {
            var t = TombstoneUpdate.Read(p.Reader());      // OnTombstone (scenestategame.cpp:9644) -> PC::FUN_14165d300
            GD.Print($"live: tombstone object {t.ObjectId} kind {t.Kind} value {t.Value} hitter {t.Hitter} pet {t.Pet} (own tomb {Tomb != null && IsInstanceValid(Tomb)})");
            if (Me.Apply(t) && Tomb != null && IsInstanceValid(Tomb))
            {
                // PC::FUN_14165d300 (pc.cpp:3464) on the own tomb: the hit sound, the break's myPC_Resurrection voice, then the state
                if (Tomb.PlayPacketSounds(t.Kind, t.Hitter, true, Constants(), remote?.ViewerPosition, remote?.HitSoundRand ?? NoHitSoundRand)
                    && player != null && IsInstanceValid(player))
                    FieldAudio.Instance?.PlayEventVoice(Ms2.Audio.EventSoundTable.MyPcResurrection, Me.User.Gender, Me.User.JobCode, true,
                        Ms2.Audio.SoundMusicEffectState.CasterMyPc,
                        player.GlobalPosition, player.GlobalPosition, OwnBuffList?.SoundPitch ?? 0);
                Tomb.Hit(t.Kind, t.Value);
                if (t.Kind == 0) Me.TombBroken();      // FUN_14165d550's last step (pc.cpp:3506)
            }
            // OnTombstone's bPet (scenestategame.cpp:9655-9675): the pc's pet goes to state 1, out of StateSummonRevive, then
            // while it is shown (vfunc_127) the system sound at its owner
            if (t.Pet) PetTombSound(t.ObjectId, remote?.PetTombHit(t.ObjectId) ?? 0);
        }
        else if (game.Is(p, Inbound.ResponseRide)) OnResponseRide(ResponseRide.Read(p.Reader(), selfObject, game.Profile));   // OnResponseRide (:12026)
        else if (game.Is(p, Inbound.RevivalCount))
        {
            var rc = RevivalCount.Read(p.Reader());
            int before = Me.MesoRevivalsUsed;
            Me.Apply(rc);   // OnRevivalCount (scenestategame.cpp:4092)
            GD.Print($"live: revival count {rc.Used}: meso revives used {before} -> {Me.MesoRevivalsUsed}");
        }
        else if (game.Is(p, Inbound.DungeonReviveCount))
        {
            Me.Apply(DungeonReviveCount.Read(p.Reader()));   // OnDungeonReviveCount (:5074)
            GD.Print($"live: dungeon revive count {Me.DungeonRevivalsUsed}");
        }
        else if (game.Is(p, Inbound.RoomStageDungeon))
            OnRoomStageDungeon(RoomStageDungeonPacket.Read(p.Reader()));   // OnRoomStageDungeon (networkservice.cpp:1082)
        else if (game.Is(p, Inbound.DungeonMission))
            OnDungeonMission(p);   // PacketHandlerManager::Dispatch: RoomStageDungeonCli::OnPacket (roomstagedungeoncli.cpp) and the party window's FUN_141a77a40
        else if (game.Is(p, Inbound.AutoRevive)) AutoReviveStarted?.Invoke(AutoRevive.Read(p.Reader()).DurationMs);   // OnAutoRevive (:4332)
        else if (game.Is(p, Inbound.ItemPutOnOrOff))
        {
            var o = ItemPutOnOrOff.Read(p.Reader(), game.Profile);   // CSceneStateGame::OnItemPutOnOrOff (scenestategame.cpp:2575); no c2s answer
            if (LiveCheck) GD.Print($"live: item put on/off {o}");
            if (o is ItemPutOnOrOff.MoveWorn move && Me.Apply(move, WornLayer, out bool movedWorn) && movedWorn) RedressOwn();   // mode 5: FUN_1411e4150 + redress + hub vfunc_22
        }
        else return false;
        return true;
    }

    /// <summary>Keys, guide record, job, trophies, mail, trade, markets, buddies, clubs and guilds. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleRecordsAndMarkets(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.KeyTable))
        {
            int mode = KeyTable.Apply(p.Reader(), game.Profile.IsGms2);   // CKeyTable::OnKeyTable (keytable.cpp:285); no ExpectEnd: the client ignores trailing bytes
            // the bindings part names a stored table's size: a short one leaves actions unbound (blank guide key caps)
            GD.Print($"live: key table mode {mode} ({KeyTable.PageCount} pages, page {KeyTable.CurrentPage}, "
                + $"{(KeyTable.UsesDefaultKeys ? "default keys" : KeyTable.Bindings.Count + " bindings")})");
            KeyTableChanged?.Invoke(mode);
        }
        else if (game.Is(p, Inbound.GuideRecord))
        {
            var r = GuideRecordIn.Read(p.Reader());   // CSceneStateGame::OnGuideRecord (scenestategame.cpp:3878): CGuideManager::ReceiveStates
            guide?.ReceiveStates(r);
            var line = new System.Text.StringBuilder($"live: guide record {r.Steps.Count} step(s) bits 0x{r.Bits:x}");
            for (int i = 0; i < r.Steps.Count; i++) line.Append(' ').Append(r.Steps[i].SaveId).Append(':').Append(r.Steps[i].Step);
            GD.Print(line.ToString());
        }
        else if (game.Is(p, Inbound.Job))
        {
            var j = JobPacket.Read(p.Reader(), game.Profile);   // CSceneStateGame::OnJob (scenestategame.cpp:7449); no ExpectEnd: the client ignores trailing bytes
            bool selfJob = j.ObjectId == selfObject;   // FindPCById: a PC not in the field yet drops the packet, as here
            if (selfJob && j.Book != null)
            {
                SkillBook = j.Book;
                // PC::GetJobGroupId / GetSubJob read the job system the book just went into (pc.cpp:1269-1277); the
                // NotifyStatusChanged(4) of modes 0/2/7 (:7463/:7485/:7506) is the HUD's redraw through Me.Changed
                Ms2.Ui.PlayerStateLive.ApplyJob(Me, j.Book, CaptionTables().Skills.Jobs);
                ListOwnBook(); SkillBookChanged?.Invoke(j.Mode);
            }
            if (selfJob && j.Mode == 2) MarkQuestAvailableDirty();   // NotifyChangeMyJob (scenestategame.cpp:7486): CQuestManager FUN_1416ca760
            if (selfJob && j.Mode is 0 or 2 or 7) OwnJobChanged?.Invoke();
            if (selfJob && j.Mode is 0 or 2 or 7) guide?.OnJobChanged(Me.User?.Job ?? 0);   // NotifyStatusChanged(4) with the sub job (scenestategame.cpp:7463/7485/7506)
            if (selfJob && j.Mode == 3) ShowJobError(j.Error, j.ErrorValue);
            // mode 2: the common resource's changeJobs effect on the PC, any PC the field has (scenestategame.cpp:7476-7481)
            if (j.Mode == 2 && remote?.PlayJobChangeEffect(j.ObjectId) == true)
            {
                if (selfJob) JobChangeEffects++;
                if (LiveCheck) GD.Print($"live: job change effect on object {j.ObjectId}");
            }
            GD.Print($"live: job mode {j.Mode} object {j.ObjectId}{(selfJob ? " SELF" : "")}" + (j.Book != null ? $" ({j.Book.Skills.Count} skills)" : j.Mode == 3 ? $" error {j.Error}" : ""));
        }
        else if (game.Is(p, Inbound.AttributePoint))
        {
            var m = AttributePointMessage.Read(p.Reader());   // OnAttributePoint (scenestategame.cpp:4270): the local player's CStatPointManager
            if (m != null) Me.StatPoints.Apply(m);
            GD.Print($"live: attribute points {m?.GetType().Name ?? "other mode"} (total {Me.StatPoints.Total}, used {Me.StatPoints.Used})");
        }
        else if (game.Is(p, Inbound.Achieve))
        {
            var m = AchieveMessage.Read(p.Reader());          // CAchieveManager::OnPacket (achievemanager.cpp:499, via networkservice.cpp:679)
            bool refresh = m != null && Achieves.Apply(m);
            if (refresh) AchievesChanged?.Invoke();
            if (LiveCheck) GD.Print($"live: achieve {m?.GetType().Name ?? "other mode"} (tally {Achieves.Sum})");
        }
        else if (game.Is(p, Inbound.Mail))
        {
            var m = MailMessage.Read(p.Reader(), game.Profile);             // CSceneStateGame::OnMail (scenestategame.cpp:11496)
            if (m != null) Mails.Apply(m, MailListOpen(), GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            GD.Print($"live: mail {m?.GetType().Name ?? "other mode"} ({Mails.Mails.Count} mails, {Mails.Unread} unread)");
        }
        else if (game.Is(p, Inbound.Trade))
        {
            var m = TradeMessage.Read(p.Reader(), game.Profile);            // CTradeManagerEx::OnTrade (trademanagerex_1.cpp, @0x14185bd20)
            if (m != null) Trades.OnTrade(m);
            GD.Print($"live: trade code {m?.Code.ToString() ?? "?"}");
        }
        else if (game.Is(p, Inbound.BlackMarket))
        {
            var m = BlackMarketMessage.Read(p.Reader(), game.Profile);      // CBlackMarketMan::OnBlackMarket (networkservice.cpp:690, @0x140a20650)
            BlackMarket.OnBlackMarket(m);
            GD.Print($"live: black market mode {m.Mode} ({BlackMarket.OwnProducts.Count} own, {BlackMarket.SearchProducts.Count} found)");
        }
        else if (game.Is(p, Inbound.MesoMarket))
        {
            var r = p.Reader();
            var m = MesoMarketMessage.Read(r, game.Profile);    // CMesoMarketMan::OnMesoMarket (networkservice.cpp:691, @0x140d6e490)
            var book = MesoMarket;
            book.OnMesoMarket(m);
            string what = m switch
            {
                MesoMarketMessage.Limits l => $"limits {l.Values}",
                MesoMarketMessage.Counts c => $"counts registered {c.RegisteredToday}, bought {c.BoughtThisMonth}",
                MesoMarketMessage.Result x => $"result {x.Code}",
                MesoMarketMessage.OwnRemoved x => $"own removed {x.Id} result {x.Code}",
                MesoMarketMessage.BuyResult x => $"buy {x.Id} result {x.Code}, bought {x.BoughtThisMonth}",
                _ => "",
            };
            GD.Print($"live: meso market mode {m.Mode} {what} ({book.OwnProducts.Count} own, {book.MarketProducts.Count} found), {r.Available} bytes left");
        }
        else if (game.Is(p, Inbound.Buddy))
        {
            var m = BuddyMessage.Read(p.Reader());            // CSceneStateGame::OnBuddy -> CBuddyManager::OnBuddy (buddymanager.cpp:95)
            if (m != null) { Buddies.Apply(m); BuddyPacket?.Invoke(m); }
#if MS2_TESTHOOKS
            buddyPackets++;
            if (CommunitySteps) buddySeen.Add(m?.Protocol ?? -1);
#endif
            if (LiveCheck) GD.Print($"live: buddy protocol {m?.Protocol.ToString() ?? "?"} ({Buddies.Count} entries, {Buddies.ReceivedCount} received, online {Buddies.OnlineCount}: {string.Join(",", Buddies.Buddies.Select(b => b.Name + "=" + b.Online))})");
        }
        else if (game.Is(p, Inbound.Club))
        {
            if (Clubs.FeatureEnabled())                                    // CClubClientManager::OnClub (clubcli.cpp:792): nothing is read with feature 0x56 off
            {
                var m = Ms2.Net.Packets.ClubPacket.Read(p.Reader(), game.Profile);
                if (m == null || !Clubs.Apply(m)) ReadNotApplied("Club", m?.Mode ?? -1);   // only a mode outside the client switch (clubcli.cpp:792: 0-0x1e less 3, 0xb, 0xe) gets here
                if (LiveCheck) GD.Print($"live: club mode {m?.Mode.ToString() ?? "?"} ({Clubs.ClubCount} clubs, {Clubs.Clubs.Sum(x => x.MemberCount)} members, {Clubs.InviteCount} invites)");
            }
        }
        else if (game.Is(p, Inbound.Guild))
        {
            var m = GuildMessage.Read(p.Reader(), game.Profile);            // CGuildManager::FUN_1413b6370 (guildmanager.cpp:301)
            if (!Guilds.Apply(m)) ReadNotApplied("Guild", m.Type);   // only a type outside the client switch (guildmanager.cpp:301-420) gets here
            RaiseGuildVsGameResult(m);
            if (LiveCheck) GD.Print($"live: guild type 0x{m.Type:x2} (guild {Guilds.GuildId}, {Guilds.MyRequests.Count} mine, {Guilds.RequestsForGuild.Count} for the guild, {Guilds.SearchResults.Count} results)");
        }
        else if (game.Is(p, Inbound.Prestige))
        {
            var m = PrestigeMessage.Read(p.Reader());         // OnPrestige (scenestategame.cpp:8815); other kinds are dropped
            // kind 2: FindPCById; the own PC's old level fills level 1 (:8856), then vfunc_140 (:8836). Other PCs'
            // user blocks take it in the field tracker
            bool ownLevel = m is PrestigeMessage.LevelUp up && up.ObjectId == selfObject && Me.User != null;
            int ownOld = ownLevel ? Me.User.PrestigeLevel : 0;
            if (m != null) Adventure.Apply(m, ownLevel ? Me.User.PrestigeLevel : null, MissionFeature());
            if (ownLevel) Me.User.PrestigeLevel = ((PrestigeMessage.LevelUp)m).Value;
            if (m is PrestigeMessage.LevelUp lu)
            {
                // :8833-8849: the PC's old level, the new; on a rise EFFECT_ADVENTURE_LEVEL_UP on it or its ridee
                int? was = ownLevel ? ownOld : lu.ObjectId == selfObject ? null : remote?.AdventureLevelUp(lu.ObjectId, lu.Value);
                if (was is { } w && lu.Value > w) PlayPcEffect(lu.ObjectId, ownLevel, AdventureLevelUpEffectKey);
                if (ownLevel) OwnAdventureLevelChanged?.Invoke(ownOld, lu.Value);
            }
            if (m != null) PrestigeReceived?.Invoke(m);
            if (LiveCheck) GD.Print($"live: prestige {m?.GetType().Name ?? "other kind"}");
        }
        else if (game.Is(p, Inbound.Lapenshard))
        {
            var m = LapenshardMessage.Read(p.Reader());        // OnLapenshard (scenestategame.cpp:8743); other modes are dropped
            if (m != null) { Lapenshards.Apply(m); LapenshardReceived?.Invoke(m); }
            GD.Print($"live: lapenshard {m?.GetType().Name ?? "other mode"} ({Lapenshards.Count} worn)");
        }
        else if (game.Is(p, Inbound.CharacterAbility))
        {
            var m = CharacterAbilityMessage.Read(p.Reader());  // CCharacterAbilityManager::OnCharacterAbility via DispatchPacket
            var table = CharacterAbilityTable;
            if (m != null && CharacterAbility.Apply(m, id => table == null || table.GetAbility(id) != null))
                CharacterAbilityReceived?.Invoke(m);
            GD.Print($"live: character ability {m?.GetType().Name ?? "other mode"} ({CharacterAbility.Ids.Count} learned)");
        }
        else return false;
        return true;
    }

    /// <summary>The own skills and combat effects, field properties, pvp and dungeons. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleSkillsAndDungeons(Ms2.Net.Wire.RawPacket p)
    {
        if (HandleOwnSkill(p)) { }
        else if (HandleCombatEffect(p)) { }
        else if (game.Is(p, Inbound.RegionSkill))
        {
            // OnRegionSkill (scenestategame.cpp:7718-7749): mode 0 adds the region skill object of the id, mode 1 removes
            // it, mode 2 stops its loop effects. The ids serve mode 5's damage; the field's RegionSkills node draws the effects.
            var m = Ms2.Net.Packets.RegionSkillMessage.Read(p.Reader());
            if (m is Ms2.Net.Packets.RegionSkillMessage.Add add) regionSkills[m.Id] = (add.SkillId, add.Level);
            // mode 1 leaves the id to the remote layer's drain (RegionSkillRemovedEvent), behind the damage packets that came
            // before it (the client's packet switch runs them in order); with no remote layer it goes now
            else if (m is Ms2.Net.Packets.RegionSkillMessage.Remove && remote == null) regionSkills.Remove(m.Id);
            if (m != null) { LogRegionSkill(m); RegionSkillReceived?.Invoke(m); }
            if (!LiveCheck) { }
            else if (m is Ms2.Net.Packets.RegionSkillMessage.Add ra) GD.Print($"live: region {ra.Id} add, skill {ra.SkillId} level {ra.Level}, owner {ra.OwnerId}, {ra.Points.Length} point(s), first {(ra.Points.Length > 0 ? ra.Points[0] : default)}");
            else if (m != null) GD.Print($"live: region {m.Id} {m.GetType().Name}");
        }
        else if (game.Is(p, Inbound.FieldProperty))
        {
            var fp = Ms2.Net.Packets.FieldPropertyMessage.Read(p.Reader(), game.Profile);
            FieldProperties.Apply(fp);   // OnFieldProperty (scenestategame.cpp:3895)
            if (fp is Ms2.Net.Packets.FieldPropertyMessage.Add { Property.Kind: var k } && !Ms2.Ui.Hud.FieldProperties.Applies(k)) ReadNotApplied("FieldProperty", k);
            else if (fp is Ms2.Net.Packets.FieldPropertyMessage.List l)
                foreach (var x in l.Properties) if (!Ms2.Ui.Hud.FieldProperties.Applies(x.Kind)) ReadNotApplied("FieldProperty", x.Kind);
        }
        else if (game.Is(p, Inbound.FieldEntrance))
            OnFieldEntrance(Ms2.Net.Packets.FieldEntrance.Read(p.Reader()));   // OnFieldEntrance (scenestategame.cpp:2366)
        else if (game.Is(p, Inbound.Pvp))
            OnPvp(Ms2.Net.Packets.PvpMessage.Read(p.Reader(), game.Profile));   // OnPvp (scenestategame.cpp:4986)
        else if (game.Is(p, Inbound.TeamPvp))
            OnTeamPvp(Ms2.Net.Packets.TeamPvpMessage.Read(p.Reader()));   // UIPvPGuildTeamDialog::vfunc_79 (uipvpguildteamdialog.cpp:230)
        else if (game.Is(p, Inbound.PlayerKillNotice))
        {
            var kn = Ms2.Net.Packets.PlayerKillNotice.Read(p.Reader());   // OnPlayerKillNotice (scenestategame.cpp:4344)
            if (LiveCheck) GD.Print($"live: kill notice mode {kn.Mode} {kn.Killer} {kn.Victim}");
            PlayerKillNoticeReceived?.Invoke(kn);
        }
        else if (game.Is(p, Inbound.DungeonMatch))
        {
            var dm = Ms2.Net.Packets.DungeonMatchError.Read(p.Reader());   // OnDungeonMatch (scenestategame.cpp:5184): mode 0 only
            if (dm != null) { GD.Print($"live: dungeon match error {dm.Error} ({dm.Param}, {dm.Name})"); DungeonMatchErrorReceived?.Invoke(dm); }
        }
        else if (game.Is(p, Inbound.DungeonHelp))
        {
            if (Ms2.Net.Packets.DungeonHelpMessage.Read(p.Reader()) is { } dh) DungeonHelpReceived?.Invoke(dh);   // uimessenger.cpp:3003
        }
        else if (game.Is(p, Inbound.DungeonWaiting))
        {
            var dw = Ms2.Net.Packets.DungeonWaiting.Read(p.Reader());   // UIDungeonLobby::OnRoomPacket (uidungeonlobby.cpp:68)
            GD.Print($"live: dungeon waiting room {dw.RoomId} size {dw.Size}");
            DungeonWaitingReceived?.Invoke(dw);
        }
        else if (game.Is(p, Inbound.ShadowExpedition))
        {
            var se = Ms2.Net.Packets.FieldGameScoreBoardPacket.Read(p.Reader());   // FieldGameScoreBoardCli::FUN_140f9c300 (uishadowexpeditionbossbar.cpp)
            GD.Print($"live: shadow expedition type {se.Type} mode {se.Mode} {se.Cur}/{se.Max}");
            ShadowExpeditionReceived?.Invoke(se);
        }
        else if (game.Is(p, Inbound.DarkStream))
        {
            var ds = Ms2.Net.Packets.DarkStreamPacket.Read(p.Reader());   // CSceneStateGame::OnDarkStream (@0x141734ca0, scenestategame.cpp:8120)
            GD.Print($"live: dark stream mode {ds.Mode} score {ds.Score} result {(ds.Result == null ? "none" : $"{ds.Result.Value0},{ds.Result.Value1},{ds.Result.Value2},{ds.Result.Value3},{ds.Result.Value4} items {ds.Result.Items.Count}")}");
            DarkStreamReceived?.Invoke(ds);
        }
        else if (game.Is(p, Inbound.DungeonReward))
        {
            var dr = Ms2.Net.Packets.DungeonRewardPacket.Read(p.Reader());   // UIDungeonRewardDialog::OnPacket (uidungeonrewarddialog.cpp:386)
            GD.Print($"live: dungeon reward mode {dr.Mode} win {dr.Win} room {dr.RoomId} meso {dr.Main.GetMeso()}+{dr.Bonus.GetMeso()} exp {dr.Main.GetExp()}+{dr.Bonus.GetExp()} items {dr.Main.Items.Count}+{dr.Bonus.Items.Count}");   // main+bonus: the window adds the bonus after its two timers (FUN_140e23690)
            DungeonRewardReceived?.Invoke(dr);
        }
        else if (game.Is(p, Inbound.RoomDungeon))
            OnRoomDungeon(Ms2.Net.Packets.RoomDungeonReply.Read(p.Reader(), game.Profile));   // OnRoomDungeon (scenestategame.cpp:4531)
        else if (game.Is(p, Inbound.WorldShareInfo))
        {
            // OnWorldShareInfo (scenestategame.cpp:9756-9784): mode 0's npc goes to the HUD's boss notice (its checks and
            // UISidePopupTalk); any other mode does nothing
            var w = Ms2.Net.Packets.WorldShareInfo.Read(p.Reader());
            WorldShareInfoNotice = null;
            if (w.Mode == 0) WorldShareInfoReceived?.Invoke(w.Npc);
            string applied = w.Mode != 0 ? "nothing" : WorldShareInfoReceived == null ? "no HUD" : WorldShareInfoNotice ?? "to the HUD";
            if (LiveCheck) GD.Print($"live: world share info mode {w.Mode} npc {w.Npc.NpcId} field {w.Npc.FieldId}: {applied}");
        }
        else if (game.Is(p, Inbound.Worldmap))
        {
            // UIWorldMapDialog::vfunc_79: mode 0 the icons (OnIconPacket), mode 1 the hot spot ranks (OnAdditionalInfoPacket)
            var w = Ms2.Net.Packets.Worldmap.Read(p.Reader());
            if (LiveCheck)
                GD.Print($"live: worldmap mode {w.Mode} npcs {w.Npcs?.Count ?? 0} extra {w.Extra?.Count ?? 0} ranks {w.Additional?.Count ?? -1}: {(WorldmapReceived != null ? "to the world map" : "no world map")}");
            WorldmapReceived?.Invoke(w);
        }
        else if (game.Is(p, Inbound.MoveEventField))
        {
            // UIWorldMapDialog::vfunc_79 (uiworldmapdialog.cpp:413-420): mode 0 notice 0xa1, mode 1 notice 0xa4, while the map is open
            var m = Ms2.Net.Packets.MoveEventField.Read(p.Reader());
            if (LiveCheck) GD.Print($"live: move event field mode {m.Mode}: {(MoveEventFieldReceived != null ? "to the world map" : "no world map")}");
            MoveEventFieldReceived?.Invoke(m.Mode);
        }
        else if (game.Is(p, Inbound.BannerList))
            AdBanners.Apply(Ms2.Net.Packets.BannerList.Read(p.Reader()));   // CAdBannerManagerCli::OnBannerList (adbannermanagercli.cpp:31): read by Merat Market, Cash Shop, AdPushLimited, and Title/BannerAdvertising
        else return false;
        return true;
    }

    /// <summary>Answers of the server's services, banners, survival, cash, pets, furnishings and vibrate objects. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleServicesAndPets(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.ServerList)) { }   // the server list sent again after the field entry: CSceneStateGame::OnPacket has no case for it (only CSceneStateLogin::OnPacket reads it, scenestatelogin.cpp:117), so the client drops it unread
        else if (game.Is(p, Inbound.World)) { }   // CSceneStateGame::OnWorld (scenestategame.cpp:3883) reads no field: it sets WorldService m_2bc = 1 (worldservice_1.cpp:459), which no port code reads
        else if (game.Is(p, Inbound.Wedding))
            OnWeddingPacket(p);   // WeddingManager::OnPacket (weddingmanager.cpp:198)
        else if (game.Is(p, Inbound.StoryBook))
            OnStoryBook(p);   // UICartoonDialog::OnBookPacket (uicameraeditdialog.cpp:724), the handler its ctor registers
        else if (game.Is(p, Inbound.BirthdayCard))
            OnBirthdayCard(p);   // CSceneStateGame::OnBirthdayCard (scenestategame.cpp:6683)
        else if (game.Is(p, Inbound.SuperWorldChat))
            OnSuperWorldChat(p);   // CNetworkService::FUN_14153f8c0 (networkservice.cpp:1204)
        else if (game.Is(p, Inbound.FieldBanner))
            OnFieldBanner(p);      // WorldService::FUN_141bd9c20 (worldservice_1.cpp:8622)
        else if (game.Is(p, Inbound.WeddingBillboard))
            OnWeddingBillboard(p);   // UIWeddingBillboardDialog's raw handler (uiweddingbillboarddialog.cpp, FUN_140fc3300)
        else if (game.Is(p, Inbound.UgcItemTitle)) OnUgcItemTitle(p);
        else if (game.Is(p, Inbound.PlayInstrument)) OnPlayInstrument(p);
        else if (game.Is(p, Inbound.Survival))
            OnSurvival(p);   // CMapleSurvivalManager::OnPacket (the restored client's maplesurvival.cpp:520)
        else if (game.Is(p, Inbound.SurvivalEvent))
            OnSurvivalEvent(p);   // CSurvivalStormManager::OnPacket (the restored client's maplesurvival.cpp:687)
        else if (game.Is(p, Inbound.DailyReset))
        {
            Quests.ResetRefreshCount();     // CQuestManager::ResetRefreshCount (questmanager_2.cpp:362)
            DailyReset?.Invoke();           // UIDailyMissionDialog FUN_140bfff90 (uidailymissiondialog.cpp:116)
            if (LiveCheck) GD.Print("live: daily reset");
        }
        else if (game.Is(p, Inbound.Mentoring))
        {
            var m = Ms2.Net.Packets.MentoringPacket.Read(p.Reader());   // CMentoringManager::OnPacket (mentoringmanager.cpp:255)
            Mentoring.OnPacket(m);
            MentoringReceived?.Invoke(m.Mode);  // UIMentoringDialog::OnPacket (@0x140e5f330), registered after the manager's handler
            if (LiveCheck) GD.Print($"live: mentoring mode {m.Mode} (mentors {Mentoring.Mentors.Count}, mentees {Mentoring.Mentees.Count}, attend {Mentoring.AttendValue}, counts {Mentoring.CountA}/{Mentoring.CountB})");
        }
        else if (game.Is(p, Inbound.LegionBattle))
        {
            var lb = Ms2.Net.Packets.LegionBattle.Read(p.Reader());   // CSceneStateGame::OnLegionBattle (scenestategame.cpp:8480-8507)
            SpawnGuarantees.Apply(lb);
            if (LiveCheck) GD.Print($"live: legion battle mode {lb.Mode} rows {lb.Rows.Count} removed {lb.RemovedFieldId} (guarantees {SpawnGuarantees.Count})");
        }
        else if (game.Is(p, Inbound.InGameRank))
        {
            var rank = Ms2.Net.Packets.InGameRankAnswer.Read(p.Reader());
            GameRanking.OnPacket(rank);   // CGameRankingCli::OnPacket (gamerankingcli.cpp:350)
            if (LiveCheck) GD.Print($"live: in-game rank mode {rank.Mode} (personal {GameRanking.PersonalLifetimeSeconds}s, board {GameRanking.BoardLifetimeMinutes}m)");
        }
        else if (game.Is(p, Inbound.PremiumClub))
            OnPremiumClub(Ms2.Net.Packets.PremiumClub.Read(p.Reader(), game.Profile));   // OnPremiumClub (scenestategame.cpp:8426)
        else if (game.Is(p, Inbound.SetPcBang))
            OnSetPcBang(Ms2.Net.Packets.SetPcBang.Read(p.Reader()));   // OnSetPcbang (scenestategame.cpp:7952)
        else if (game.Is(p, Inbound.PcBangBonus))
            OnPcBangBonus(Ms2.Net.Packets.PcBangBonus.Read(p.Reader(), game.Profile));   // UIPcBangDialog::OnPacket (uipcbangdialog.cpp:269)
        else if (game.Is(p, Inbound.Cash))
            OnCash(Ms2.Net.Packets.CashPacket.Read(p.Reader()));   // CCashMarketMan::OnCash (cashinventorybag.cpp:304)
        else if (game.Is(p, Inbound.SmartRecommendBilling))
            OnSmartRecommendBilling(Ms2.Net.Packets.SmartRecommendBillingReply.Read(p.Reader()));   // UISmartRecommendBillingDialog::vfunc_79 (uismartrecommendbillingdialog.cpp:145)
        else if (game.Is(p, Inbound.SteamCashShop))
        {
            // SteamCashShop (networkservice.cpp:703): the platform's own layout
            if (game.Profile.IsGms2) OnNexonCash(Ms2.Net.Packets.NexonCashMessage.Read(p.Reader()));
            else OnSteamCashShop(Ms2.Net.Packets.SteamCashShop.Read(p.Reader()));
        }
        else if (game.Is(p, Inbound.ResponsePet))
            OnResponsePet(p);   // CPetManager::OnResponsePet (petmanager.cpp:722): the summon modes; the pet window's modes are read and left
        else if (game.Is(p, Inbound.FunctionCube))
            OnFunctionCube(p);
        else if (game.Is(p, Inbound.FurnishingInventory))
            Furnishing.Apply(Ms2.Net.Packets.FurnishingInventory.Read(p.Reader(), game.Profile));   // OnFurnishingInventory (scenestategame.cpp:9373): the cube stock the palette counts
        else if (game.Is(p, Inbound.FurnishingStorage))
            OnFurnishingStorage(Ms2.Net.Packets.FurnishingStorage.Read(p.Reader(), game.Profile));
        else if (game.Is(p, Inbound.Vibrate))
        {
            var v = Ms2.Net.Packets.Vibrate.Read(p.Reader(), game.Profile);   // OnVibrate (scenestategame.cpp:5981)
            var level = v.Mode is 0 or 1 ? SkillRows?.Invoke((uint)v.SkillId)?.GetLevelData(v.Level) : null;
            var (offence, force, tags) = FieldVibrates.Attack(v, level);
            var outcome = Vibrates.Apply(v, offence, (uint)ServerTick, force, tags);
            if (LogPackets) GD.Print($"live: Vibrate mode {v.Mode} '{v.Entity}' skill {v.SkillId}/{v.Level}: {outcome}");
        }
        else if (game.Is(p, Inbound.HideVibrate))
            Vibrates.Hide(Ms2.Net.Packets.VibrateName.Read(p.Reader()), (uint)ServerTick);   // OnHideVibrate (scenestategame.cpp:6018)
        else if (game.Is(p, Inbound.ShowVibrate))
            Vibrates.Show(Ms2.Net.Packets.VibrateName.Read(p.Reader()));   // OnShowVibrate (scenestategame.cpp:6026)
        else return false;
        return true;
    }

    /// <summary>Skill damage, mastery, fishing, field objects, user environment, home commands and user content. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleDamageAndWork(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.SkillDamage))
        {
            // The records that hit the own player; MasteryEvents applies the client's mode drops (3 needs its PC, 5 its
            // region skill object). One event per target record (MyPC::vfunc_113 posts each).
            var d = SkillDamage.Read(p.Reader(), game.Profile);
            // OnRegionSkillDamage's region hit effect, here in packet order: the remote layer's queue takes only damage
            // with targets, and is drained after the region's remove when both came in one read
            if (d.Mode == 5 && d.Raw == null)
            {
                var hit = FieldEffects?.PlayHit(d.RegionId);
                if (LiveCheck) GD.Print($"live: region {d.RegionId} damage, {d.Targets.Count} target(s) [{string.Join(' ', d.Targets.Select(t => $"{t.TargetId}:{t.Hits.Length}"))}] owner {d.OwnerId} attack {d.AttackPoint}, hit effect {hit ?? "no field"}");
            }
            // mode 3's caster test is PCBase (players, npcs and pets; the tracker keeps the first two, and a pet
            // is a PCBase in the client, so a pet's DoT on the own player cancels there but not here yet)
            // a mode 5 packet ends at a target npc with property tag 0x1d and no anchors (scenestategame.cpp:7793-7820): no
            // vfunc_35 and no vfunc_113 for it or any target after it
            int reached = remote?.RecordsReached(d) ?? d.Targets.Count;
            foreach (var total in Ms2.Ui.Hud.MasteryEvents.SelfRecords(d, selfObject,
                         id => remote?.Tracker.HasObject(id) ?? (id == selfObject),
                         id => remote?.Tracker.HasObject(id) ?? (id == selfObject), regionSkills.ContainsKey, reached))
            {
                MarkCombatNow();
                SelfDamaged?.Invoke(total);
            }
            if (d.OwnerId == selfObject && selfObject != 0)
            {
                for (int ti = 0; ti < reached; ti++)
                    if (d.Targets[ti].TargetId != selfObject) { MarkCombatNow(); break; }
            }
            ReactToHits(d);   // PC::vfunc_33 and vfunc_35 on the own PC (LiveSession.Hits.cs)
            // CSceneStateGame::FUN_14171e860 (scenestategame.cpp:7127-7143), mode 7: the own pc lets go of the grabber
            if (d.Mode == 7 && d.Released != null && d.Released.Contains(selfObject) && player != null)
            {
                bool released = player.GrabRelease(d.TargetId);
                if (LiveCheck) GD.Print($"live: mode 7 of {d.TargetId} names the own player: {(released ? "grab released" : "not held by it")}");
            }
            // PCBase::vfunc_113 (RecordDamage) at the end of the hit object's vfunc_33/34/35, for every record
            BattleRecords.Record(d, objectInField ??= ObjectInField, objectInField, isRegionSkill ??= regionSkills.ContainsKey, reached);
        }
        else if (game.Is(p, Inbound.Mastery))
        {
            var m = MasteryMessage.Read(p.Reader());          // CSceneStateGame::OnMastery (scenestategame.cpp:3920)
            if (m != null && Me.User != null)                 // only with a local player
            {
                if (!Mastery.Loaded) Mastery.Load(Me.User.Mastery);
                uint gain = 0; int oldGrade = 0; bool up = false;
                if (m is MasteryMessage.ExpChanged e)
                {
                    var table = MasteryTable ?? Ms2.Ui.Items.MasteryRecipeTable.Empty;
                    (gain, oldGrade, up) = Mastery.SetExp(e.Type, e.Exp, table.Grade);
                    if (Me.User.Mastery is { } mx && (uint)e.Type < mx.Length) mx[e.Type] = e.Exp;
                }
                else if (m is MasteryMessage.RewardReceived r) Mastery.MarkReceived(r.RewardId);
                MasteryReceived?.Invoke(m, gain, oldGrade, up);
            }
            if (LiveCheck) GD.Print($"live: mastery {m?.GetType().Name ?? "other mode"}");
        }
        else if (game.Is(p, Inbound.Fishing))
            OnFishing(p.Reader());   // feature 0xb, then every mode (LiveSession.Fishing.cs); the book keeps modes 7 and 8
        else if (game.Is(p, Inbound.StateFishingData))
            OnStateFishingData(StateFishingDataPacket.Read(p.Reader()));   // OnStateFishingData (scenestategame.cpp:8510)
        else if (game.Is(p, Inbound.Breakable))
            Breakables.Apply(BreakableUpdate.Read(p.Reader()));     // OnBreakable (scenestategame.cpp:3667)
        else if (game.Is(p, Inbound.Liftable))
            Liftables.Apply(LiftableUpdate.Read(p.Reader()));       // OnLiftable (scenestategame.cpp:11941)
        else if (game.Is(p, Inbound.MassiveEvent))
            MassiveEventReceived?.Invoke(MassiveEventMessage.Read(p.Reader()));     // OnMassiveEvent (scenestategame.cpp:3858): the pane 0x4e4c reads it
        else if (game.Is(p, Inbound.RoomTimer))
            RoomTimerReceived?.Invoke(RoomTimerMessage.Read(p.Reader()));     // RoomTimerManager::Dispatch (scenestategame.cpp:1574)
        else if (game.Is(p, Inbound.MinimapPing))
            MinimapPinged?.Invoke(MinimapPingMessage.Read(p.Reader()));     // OnMinimapPing (scenestategame.cpp:6806)
        else if (game.Is(p, Inbound.UserEnv))
        {
            var m = UserEnvMessage.Read(p.Reader());          // OnUserEnv (scenestategame.cpp:4414); the other modes are not kept
            if (m is UserEnvMessage.Collection c) { CollectionGrades = c.Grades; CollectionChanged?.Invoke(); }
            else if (m != null)
            {
                Me.Apply(m);
                if (m is UserEnvMessage.TitleChanged tc && tc.ObjectId != Me.ObjectId)
                {
                    // mode 1 on another PC: FindPCById, else nothing (scenestategame.cpp:4416-4421)
                    bool tagged = remote != null && remote.SetTitle(tc.ObjectId, tc.Title);
                    if (LiveCheck) GD.Print($"live: title {tc.Title} on player {tc.ObjectId}: {(tagged ? $"tag '{remote.ShownName(tc.ObjectId)}'" : "not here")}");
                }
                if (m is UserEnvMessage.TitleAdded ta) TitleAdded?.Invoke(ta.Id);   // mode 0: the reward notify's title toast (:4424-4433)
                Mastery.SeparateOtherHomes = game.Profile.IsGms2;
                if (Mastery.Apply(m)) MasteryEnvChanged?.Invoke();
                if (Fame.Apply(m) is var fame && fame != Ms2.Ui.FameBook.Change.None)    // modes 0xa-0xd
                {
                    if (LiveCheck)
                        GD.Print($"live: fame {fame}: points {string.Join(",", Fame.Points.Select(kv => $"{kv.Key}={kv.Value}"))}, log {Fame.Log.Count()}");
                    FameChanged?.Invoke(fame);
                }
            }
            GD.Print($"live: user env {m?.GetType().Name ?? "other mode"} ({Me.Titles.Count} titles)");
        }
        else if (game.Is(p, Inbound.HomeCommand))
        {
            var m = HomeCommend.Read(p.Reader());             // OnHomeCommand (scenestategame.cpp:7975) mode 1
            if (m != null) Me.Apply(m);
            var vt = m == null ? HomeCommandVoteTime.Read(p.Reader()) : null;      // modes 0 / 2: the own last home vote
            Housing.Apply(vt, accountId);
            GD.Print($"live: home command {(m != null ? $"score {m.Point} object {m.ObjectId}" : vt != null ? $"vote time {vt.Time} account {vt.AccountId}" : "other mode")}");
        }
        else if (game.Is(p, Inbound.Ugc))
        {
            switch (UgcMessage.Read(p.Reader(), game.Profile))
            {
                case UgcProfileImage pi: OnProfileImage(pi); break;
                case UgcSetMode sm: ProfileImageService.Images.Mode = sm.Value; GD.Print($"live: ugc mode {sm.Value}"); break;
                case UgcItemLookChanged il: OnUgcItemLook(il); break;
                case UgcBlueprintLookChanged bl: OnUgcBlueprintLook(bl); break;
                case UgcUploadError ue: GD.Print($"live: ugc upload error kind {ue.Kind} err 0x{ue.Error:x2}"); UgcUploadAnswer?.Invoke(ue); break;
                case UgcUploadAccepted ua: GD.Print($"live: ugc upload accepted kind {ua.Kind} uid {ua.Uid}"); UgcUploadAnswer?.Invoke(ua); break;
                case UgcUploadPath up: GD.Print($"live: ugc upload stored kind {up.Kind} uid {up.Uid} path {up.Path}"); UgcUploadAnswer?.Invoke(up); break;
                case UgcGetCostTable ct:
                    MeratHeld.CostTable.Clear();
                    foreach (var kv in ct.Steps) MeratHeld.CostTable[kv.Key] = kv.Value;
                    break;
                case var bm when bm is UgcBannersLoaded or UgcBannerRegistration or UgcReserveBannerList or UgcReserveBannersConfirmed or UgcBannerPreReserve:
                    UgcBannerMessage?.Invoke(bm); break;
                case var other: GD.Print($"live: ugc mode 0x{other.Mode:x2} (not read)"); break;
            }
        }
        else if (game.Is(p, Inbound.ProxyGameObj))
        {
            var proxy = ProxyGameObj.Read(p.Reader());
            Me.Apply(proxy);                                  // the own AddPlayer proxy's trophy counts
            KeepPlayerProxy(proxy);
            KeepPetProxy(proxy);
        }
        else return false;
        return true;
    }

    /// <summary>Skill points and books, portals, interact objects, events, cubes, emotes and server moves. True when the packet was one of these (<see cref="Handle"/>).</summary>
    bool HandleListsAndCubes(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.SkillPoint))
        {
            SkillPoints.Apply(SkillPointPacket.Read(p.Reader(), game.Profile));   // CSceneStateGame::OnSkillPoint (scenestategame.cpp:4241)
            SkillPointsChanged?.Invoke();
            GD.Print($"live: skill points rank 1 {SkillPoints.RankTotal(1)} rank 2 {SkillPoints.RankTotal(2)} extra {SkillPoints.Extra}");
        }
        else if (game.Is(p, Inbound.CheckCharNameResult))
        {
            var m = CheckCharNameResult.Read(p.Reader());
            GD.Print($"live: char name check: used {m.Used}, item {m.ItemUid}");
            CharNameChecked?.Invoke(m);
        }
        else if (game.Is(p, Inbound.SkillMacro))
        {
            var m = SkillMacroPacket.Read(p.Reader());      // CSceneStateGame::OnSkillMacro @0x141737d60
            GD.Print($"live: skill macro mode {m.Mode} ({m.Tabs.Count} tabs)");
            if (m.Mode == 2) CompactConfigs = m.Tabs;       // CSkillSystem::FUN_141767ae0
            else if (m.Mode == 0) SkillMacro?.Invoke(m);    // the open window's vfunc_79
        }
        else if (game.Is(p, Inbound.SkillBookTree))
        {
            var t = SkillBookTreePacket.Read(p.Reader(), game.Profile);   // UISkillBookTreeDialog::vfunc_79 (uiskillbookautodistributedialog.cpp:1962)
            GD.Print($"live: skill book tree mode {t.Mode} ({t.Tabs.Count} tabs)");
            SkillBookTree?.Invoke(t);
        }
        else if (game.Is(p, Inbound.FieldPortal)) OnFieldPortal(FieldPortalMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.InteractObject)) OnInteractObject(InteractObjectMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.InteractNpc)) OnInteractNpc(InteractNpcMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.GameEvent))
        {
            var ge = GameEventMessage.Read(p.Reader(), game.Profile.IsGms2);
            OnGameEvent(ge);
            ReactorRules.Apply(ge);   // GameEventManagerCli's reactor context (CGameRule)
            TreeWaterings.Apply(ge);  // and its tree watering context (GameEventTreeWatering)
            TrafficOptimizer.Apply(ge);   // GameEventTrafficOptimizerCli::OnStart / vfunc_6
            ConstructShowItems.Apply(ge);   // GameEventConstructShowItem::OnStart / vfunc_6
        }
        else if (game.Is(p, Inbound.GameEventUserValue)) UserValues.Apply(GameEventUserValueMessage.Read(p.Reader()));   // FUN_140930fe0 @0x140930fe0
        else if (game.Is(p, Inbound.Attendance)) OnAttendance(AttendanceMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.BonusGame)) { if (RouletteMessage.Read(p.Reader()) is { } rm) RouletteReceived?.Invoke(rm, Roulette.Apply(rm)); }   // UIRouletteDialog::OnRoulettePacket @0x141ac5e70
        else if (game.Is(p, Inbound.Gamble)) GambleReceived?.Invoke(GambleMessage.Read(p.Reader()));   // UIGambleDialog vfunc_79 @0x1419354f0
        else if (game.Is(p, Inbound.EventReward)) { EventRewardReceived?.Invoke(EventRewardMessage.Read(p.Reader())); if (EventRewardGrant.Read(p.Reader()) is { } grant) EventRewardGranted?.Invoke(grant); if (BingoStateMessage.Read(p.Reader()) is { } bingo) BingoStateReceived?.Invoke(bingo); if (BurningLevelups.Held.Count > 0 && BurningLevelupReply.Read(p.Reader()) is { } burning) BurningLevelupReplied?.Invoke(burning); }   // FUN_140e47f10 @0x140e47f10
        else if (game.Is(p, Inbound.Reactor)) OnReactor(ReactorMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.TreeWatering)) OnTreeWatering(TreeWateringMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.ResponseCube)) OnResponseCube(p);
        else if (game.Is(p, Inbound.HomeBank)) OnHomeBank(HomeServiceUsed.Read(p.Reader()));
        else if (game.Is(p, Inbound.HomeDoctor)) OnHomeDoctor(HomeServiceUsed.Read(p.Reader()));
        else if (game.Is(p, Inbound.LoadCubes)) OnLoadCubes(p);
        else if (game.Is(p, Inbound.LoadUgcMap)) OnLoadUgcMap(p);
        else if (game.Is(p, Inbound.SetCraftMode)) OnSetCraftMode(SetCraftMode.Read(p.Reader()));
        else if (game.Is(p, Inbound.GuideObject)) { var go = GuideObjectMessage.Read(p.Reader(), game.Profile); if (go != null) OnGuideObject(go); }
        else if (game.Is(p, Inbound.Emote)) OnEmote(EmoteMessage.Read(p.Reader(), game.Profile));
        else if (game.Is(p, Inbound.ChatStamp)) OnChatStamp(ChatStampMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.GameToLogin)) OnGameToLogin(GameToLogin.Read(p.Reader()));
        else if (game.Is(p, Inbound.GameToGame)) OnGameToGame(GameToGame.Read(p.Reader()));
        else if (game.Is(p, Inbound.DynamicChannel)) OnDynamicChannel(DynamicChannelMessage.Read(p.Reader()));
        else if (game.Is(p, Inbound.Extension)) OnExtension(p);
        else if (game.Is(p, Inbound.Gvg)) OnGvg(p);
        else if (HandleSessionPacket(p)) { }
        else if (game.Is(p, Inbound.Reconnect) || game.Is(p, Inbound.ReconnectUnk) || game.Is(p, Inbound.FinalizeReconnect)) { }   // handled on the session's network loop
        else if (game.Is(p, Inbound.EnterUgcMap))
        {
            var m = EnterUgcMapMessage.Read(p.Reader());
            GD.Print($"live: EnterUgcMap mode {m.Mode}");
            PortalAction.OnEnterUgcMap(m);
        }
        else if (game.Is(p, Inbound.GlobalFactor))
        {
            bool first = Factors.Apply(p.Reader());   // CSceneStateGame::OnGlobalFactor (scenestategame.cpp:4851): taken once
            if (first) DataCache.SetQuestRates(Factors.QuestRates);   // QuestDataTable::FUN_14074ee30: the quests' exp and meso
            GD.Print($"live: global factor {(first ? "applied" : "ignored (already taken)")}");
        }
        else if (p.Opcode == Ms2.Net.Packets.DialectExtension.RechargeRefundOp && game.Profile.ExtendedValues)
        {
            // the extended dialect's recharge refund; a malformed body is ignored (the other 0xE000-0xE00E packets fall to the quiet branch below)
            if (Ms2.Net.Packets.RechargeRefund.TryRead(p.Body, out var refund)) Cooltimes.Refund(refund);
        }
        else if (p.Opcode == Ms2.Net.Packets.DialectExtension.FieldRewardsOp && game.Profile.ExtendedValues)
        {
            if (Ms2.Net.Packets.FieldRewardMessage.TryRead(p.Body, out var rewards)) FieldRewards.Apply(rewards);
        }
        else return false;
        return true;
    }

    /// <summary>
    /// OnCharacterProfileImage (@0x14188e200) in the field: the PC of the object id, if there is one, gets its picture's path
    /// (FUN_141028be0 with a download: one starts when the file is not there), and the windows refresh with the key
    /// (UIUGCEventDispatcher vfunc_1). The PC's own picture changes only when a download arrives (<see cref="PictureArrived"/>).
    /// The login server's form (object id 0) is read in the lobby (<see cref="OnLobbyProfileImage"/>).
    /// </summary>
    /// <summary>
    /// CUgcManager::OnItemLookChanged (@0x14188e5b0): only the local player's own item; modes 0x0d / 0x0f take the bag item
    /// (g_143ab2a90), mode 0x0e the furnishing storage item (DAT_143ab2e20, the warehouse item table, <see cref="Furnishing"/>);
    /// subscribers update the active upload viewer's item uid (m_spViewer->vfunc_12, ugcmanager_4.cpp:3663-3664) and show the
    /// rename box of an open 0x4e69 (:3665-3667).
    /// </summary>
    void OnUgcItemLook(UgcItemLookChanged m)
    {
        if (m.ObjectId == 0 || m.ObjectId != Me.ObjectId) return;
        var item = m.LookMode == 0x0e ? Furnishing.SetUgcLook(m.ItemUid, m.Look) : Items.SetUgcLook(m.ItemUid, m.Look);
        GD.Print($"live: ugc item look mode 0x{m.LookMode:x2} item {m.ItemId} uid {m.ItemUid} {(item != null ? "applied" : m.LookMode == 0x0e ? "not in the furnishing storage" : "not in the bag")}");
        if (item != null) UgcItemLookApplied?.Invoke(m.LookMode, item);
    }

    /// <summary>CUgcManager::OnBlueprintLookChanged (@0x14188e930): the local player's own bag item takes the look.</summary>
    void OnUgcBlueprintLook(UgcBlueprintLookChanged m)
    {
        if (m.ObjectId == 0 || m.ObjectId != Me.ObjectId) return;
        var item = Items.SetUgcLook(m.ItemUid, m.Look);
        GD.Print($"live: ugc blueprint look item {m.ItemId} uid {m.ItemUid} {(item != null ? "applied" : "not in the bag")}");
        if (item != null) UgcBlueprintLookApplied?.Invoke(item);
    }

    void OnProfileImage(UgcProfileImage pi)
    {
        var images = ProfileImageService.Images;
        string key = images.Mode == 1 ? "" : pi.Key ?? "";
        long id = pi.ObjectId == selfObject ? CharacterId
            : remote?.Tracker.Snapshot().FirstOrDefault(a => a.Add?.ObjectId == pi.ObjectId)?.Add?.User?.CharacterId ?? 0;
        if (LiveCheck) GD.Print($"live: profile picture object {pi.ObjectId} char {pi.CharacterId} '{key}'{(id == 0 ? " (no such PC)" : "")}");
        if (id == 0) return;
        images.Path(id, key, false);
        images.Changed(pi.CharacterId, key);
    }

    /// <summary>CUgcDownloadProfile::ProcessResult (@0x1418714a0), outside the lobby with the own PC there: the key becomes the
    /// picture of the own PC when the id is its own, else of the field's user of that id.</summary>
    void PictureArrived(long characterId, string key)
    {
        if (game == null || selfObject < 0) return;
        if (characterId == CharacterId) { if (Me.User != null) Me.User.Picture = key; return; }
        var u = remote?.Tracker.Snapshot().FirstOrDefault(a => a.Add?.User?.CharacterId == characterId)?.Add?.User;
        if (u != null) u.Picture = key;
    }

    /// <summary>CUgcUploadCtrl's user: DAT_143ab2830 (UIServerListDialog::GetServerId(), the picked server), the account and
    /// the own character.</summary>
    public Ms2.Ui.Hud.UgcUser UgcUser => new(Session.ServerId, accountId, CharacterId);

    /// <summary>
    /// The lobby's login packets between requests: a request's own reply comes while it is <see cref="Busy"/>, so the ones
    /// read here would only be skipped by the next request. The Ugc profile picture answer is applied
    /// (<see cref="OnLobbyProfileImage"/>), the rest dropped.
    /// </summary>
    /// <summary>EventReward 0x10 on the login connection (OnEventReward -> UICharacterListDialog::OnBurningLevelupRewardTaken): the
    /// character a burning level-up event was picked for.</summary>
    public event Action<long> LobbyBurningLevelupPicked;

    /// <summary>The login answer's burning level-up events (the same GameEvent load the login notice reads) and the player's event values
    /// (GameEventUserValue, scenestatemulti.cpp:454), which the character list's burning icons, desc button and pick box read.</summary>
    void ApplyLobbyBurning(LoginOutcome o)
    {
        BurningLevelups.Clear();
        foreach (var ge in o.GameEvents) BurningLevelups.Apply(ge);
        foreach (var uv in o.UserValues) UserValues.Apply(uv);
    }

    void PumpLogin()
    {
        if (Busy || login == null) return;
        while (login.Incoming.TryDequeue(out var p))
        {
            if (login.Is(p, Inbound.GameEvent))
            {
                if (LoginClient.ReadGameEvent(p, login.Profile.IsGms2) is { } ge)
                {
                    LoginNotice.Apply(ge);   // GameEventLoginNotice::OnStart / vfunc_6
                    BurningLevelups.Apply(ge);
                    LobbyMap.Apply(ge);   // GameEventLobbyMap::OnStart / vfunc_6, then OnGameEventChanged
                    CharacterCount.Apply(ge);
                }
                continue;
            }
            if (login.Is(p, Inbound.GameEventUserValue))
            {
                if (LoginClient.ReadUserValue(p) is { } uv) UserValues.Apply(uv);   // scenestatemulti.cpp:454
                continue;
            }
            if (login.Is(p, Inbound.SyncWorld))
            {
                // CSceneStateMulti::OnServerTimePacket (@0x14174fcc0, scenestatemulti.cpp:766): m_nServerTime, read by GetLobbyMap
                try { LobbyMap.SyncTime = SyncWorldMessage.Read(p.Reader()).ServerTime; }
                catch (Exception ex) { GD.PushWarning("live: lobby sync world: " + ex.Message); }
                continue;
            }
            if (login.Is(p, Inbound.EventReward))
            {
                // CSceneStateMulti::OnEventReward (@0x141750050, scenestatemulti.cpp:850-858): kind 0x10 goes to the character list
                try { if (BurningLevelupPicked.Read(p.Reader()) is { } picked) LobbyBurningLevelupPicked?.Invoke(picked.CharacterId); }
                catch (Exception ex) { GD.PushWarning("live: lobby event reward: " + ex.Message); }
                continue;
            }
            if (!login.Is(p, Inbound.Ugc)) continue;
            try { if (UgcMessage.Read(p.Reader()) is UgcProfileImage pi) OnLobbyProfileImage(pi); }
            catch (Exception ex) { GD.PushWarning("live: lobby ugc: " + ex.Message); }
        }
    }

    /// <summary>
    /// OnCharacterProfileImage (@0x14188e200) with object id 0, the login server's answer to the list's Ugc 11: the character
    /// list's entry gets the key (SetCharacterText) and its file is downloaded when it is not there (FUN_141884e30); the
    /// download refreshes the row. The client does this only while the character list is the scene (0x620000d); here the
    /// entry is kept in any lobby scene, as the list opens from it after the create screen's deferred scene change.
    /// </summary>
    void OnLobbyProfileImage(UgcProfileImage pi)
    {
        var images = ProfileImageService.Images;
        string key = images.Mode == 1 ? "" : pi.Key ?? "";
        var e = Session.Characters?.FirstOrDefault(c => c.User.CharacterId == pi.CharacterId);
        GD.Print($"live: lobby profile picture char {pi.CharacterId} '{key}'{(e == null ? " (not on the list)" : "")}");
        if (e == null) return;
        e.Picture = key;
        images.Path(pi.CharacterId, key, false);
    }

    /// <summary>
    /// CUgcManager::FUN_141880600's upload for a character just made (<paramref name="png"/>: its 107x107 shot): kind 5 with
    /// the user's type and account and the new character's id (also the upload's value), posted to urq.aspx. The answer
    /// (FUN_141882d80 outside the field, which reads no code: the text is the key) goes to the character list's
    /// FUN_1418ed4e0: Ugc 11 with the key on the login connection when the character is on the list. No upload base
    /// (result 1): SendUGCMode0 on the login connection.
    /// </summary>
    public void UploadNewCharacterPicture(long characterId, byte[] png)
    {
        if (png == null || png.Length == 0 || png.Length >= ProfileImages.MaxUploadSize) return;
        var body = ProfileImages.UploadBody(Session.ServerId, ProfileImages.ProfileKind, accountId, characterId, 0, characterId, png);
        bool sent = ProfileImageService.Post(body, text =>
        {
            GD.Print($"live: new character picture uploaded for {characterId}: '{text}'");
            if (Session.Characters?.Any(c => c.User.CharacterId == characterId) == true) SendLogin(new UgcProfileImageRequest(text ?? ""));
        });
        if (!sent) { GD.Print("live: no upload base, the new character gets no picture"); SendLogin(new UgcUploadFailedRequest()); }
    }

    /// <summary>UILoginNotice::SendNoticeDialog (@0x140ea64e0): the packet goes out on the login connection the lobby is on.</summary>
    public void SendLobby(Ms2.Net.Wire.IOutPacket pk) => SendLogin(pk);

    void SendLogin(Ms2.Net.Wire.IOutPacket pk)
    {
        var l = login;
        if (l == null || game != null) return;
        l.SendAsync(pk).ContinueWith(t => EngineCalls.Warn($"live: login send {pk.GetType().Name} failed: {t.Exception?.GetBaseException().Message}"),
            System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>CUgcManager's SendUGCMode* packets, while the game connection is up.</summary>
    public void SendUgc(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game == null) return;
        if (LiveCheck) GD.Print($"live: sent ugc {packet.GetType().Name}");
        Send(packet);
    }

    /// <summary>CPersonalInfoAgreement::SendAgreement (@0x141261dd0, gameoptionstruct.cpp:3445-3452).</summary>
    public void SendPersonalInfoAgreement(int group, int flags)
    {
        if (game != null) Send(new PersonalInfoAgreement(group, flags));
    }

    /// <summary>MyPC::SendHouseSetting's packet (mypc.cpp:4379-4384), while the game connection is up.</summary>
    public void SendHouseSetting(byte kind, string value, bool flag)
    {
        if (game != null) Send(new HouseSettingRequest(kind, value, flag));
    }

    /// <summary>UIHomeOptionDialog::SendRequestCubeMode42 / Mode43 (uihomeoptiondialog.cpp:254-275), the two packets of one permission row.</summary>
    public void SendHomeOptionRow(int row, bool on, int level)
    {
        if (game == null) return;
        Send(new HomeOptionRowSwitchRequest((byte) row, on));
        Send(new HomeOptionRowLevelRequest((byte) row, (byte) level));
    }

    /// <summary>UIHomeOptionDialog::SendRequestCubeMode49 (uihomeoptiondialog.cpp:276-283): the packet that sends the home's visitors out.</summary>
    public void SendHomeKickUsers()
    {
        if (game != null) Send(new HomeKickUsersRequest());
    }

    /// <summary>UIHomeInsideOptionDialog::FUN_140c280d0 (uihomeinsideoptiondialog.cpp:200-233): one of the three selections.</summary>
    public void SendHomeInsideOption(byte mode, byte index) { if (game != null) Send(new HomeInsideOptionRequest(mode, index)); }

    /// <summary>UIHomeMenuDialog::SendRequestCube (uihomemenudialog.cpp:759-776): the packet that demolishes the home.</summary>
    public void SendHomeDemolish()
    {
        if (game == null) return;
        Send(new HomeDemolishRequest());
        if (LiveCheck) GD.Print("live: RequestCube 0x1f (home demolish) sent");
    }

    /// <summary>UIHomeSaveSlotDialog's sends (unit_140fa9eb0_uihomesaveslotdialog.cpp): RequestCube 0x2e / 0x2f / 0x23 (design) and 0x40 / 0x41 (blueprint).</summary>
    public void SendHomeDesignSave(int slot, string name) { if (game != null) Send(new HomeDesignSaveRequest(slot, name)); }
    public void SendHomeDesignLoadDirect(int slot) { if (game != null) Send(new HomeDesignLoadDirectRequest(slot)); }
    public void SendHomeBlueprintSave(int slot, string name) { if (game != null) Send(new HomeBlueprintSaveRequest(slot, name)); }
    public void SendHomeBlueprintLoad(int slot) { if (game != null) Send(new HomeBlueprintLoadRequest(slot)); }

    /// <summary>CNetworkService::SendRequestQuit (@0x141538820, networkservice.cpp:501-505): flushes guide state (SendFunctionCube) and sends RequestQuit(0).</summary>
    public void SendRequestQuit()
    {
        SendChannelFunctionCube();
        if (game != null) Send(new RequestQuit(RequestQuit.SelectCharacter));
    }

    /// <summary>CNetworkService::SendRequestQuitAndDisconnect (@0x1415388a0, networkservice.cpp:507-512): flushes guide state, sends RequestQuit(1), and closes the active connection.
    /// The returned task completes when the packet is written and the connection closed, so the caller lets the process quit only then
    /// (the client's net thread writes the queued packet before the process ends).</summary>
    public System.Threading.Tasks.Task SendRequestQuitAndDisconnect()
    {
        System.Threading.Tasks.Task flushed = System.Threading.Tasks.Task.CompletedTask;
        SendChannelFunctionCube();
        var active = game ?? login;
        StopCombatEffects();   // before the player goes, so the blink's end restores its alpha (as OnGameToLogin)
        if (player != null && IsInstanceValid(player))
        {
            // the leave that follows (ReturnToLoginScene -> DropOwnPc) finds no player: its kept effects stop here (~State, state.cpp:574-577)
            player.SwimEffectsFree();
            player.StateEffects.StopAll();
            player.PlayInstrumentFx.Drop();
            player.InstrumentModels.Drop();
            player.FishingModels.Drop();
            player.Live = false; player.DeadFlag = false;
        }
        player = null;
        // reconnectionmanagercli.cpp:322-327 resets the reconnect manager before this send; the leave's ResetReconnect finds no game
        ProfileImageService.CancelRankings();
        ProfileImageService.CancelUploads();
        ProfileImageService.ReleaseProductIcons();
        ProfileImageService.ReleaseFieldBanners();
        ClearOwnRideLook();
        ProfileImageService.ReleaseLooks();
        BannerImageService.ReleaseAll();
        AdBanners.Clear();
        gameRanking?.Clear();
        game?.Reconnection.Reset();
        var g = game; game = null;
        gameGeneration++;
        var l = login; login = null;
        // The client queues the packet and marks the socket to disconnect (networkservice.cpp:507-512): the send is not awaited here;
        // the connection closes once the packet is written.
        if (active != null && !active.IsClosed)
        {
            try { flushed = active.SendAsync(new RequestQuit(RequestQuit.Disconnect)).ContinueWith(_ => active.Dispose(), System.Threading.Tasks.TaskScheduler.Default); }
            catch (Exception ex) { GD.PushWarning("live: RequestQuit send failed: " + ex.Message); active.Dispose(); }
        }
        if (g != null && g != active) g.Dispose();
        if (l != null && l != active) l.Dispose();
        return flushed;
    }

#if MS2_LIVEDRIVE
    /// <summary>Headless drive (MS2_LIVE_AUTO=1): the login button, then start with the first character.</summary>
    public static async Task AutoDrive(GameFlow flow)
    {
        if (TestHooks.Env(Hook.LIVE_AUTO) != "1") return;
        if (int.TryParse(TestHooks.Env(Hook.LIVE_RELOGIN), out int relogins) && relogins > 0) {
#if MS2_TESTHOOKS
            await ReloginDrive(flow, relogins);
#endif
            return;
        }
        var tree = flow.GetTree();
        // wall-clock waits (LiveWait): the counts are frames at 60 a second, whatever the frame rate is (vsync off runs uncapped)
        Task Frames(int n) => LiveWait.Frames(tree, n);
        Task Until(Func<bool> c, int max = 6000) => LiveWait.Until(tree, c, max);
        // a new character's opening cut scene movie covers the field: skipped as the combat run's skipmovie does (Esc
        // asks the skip box, its first button stops the movie)
        async Task SkipOpeningMovie(Ui.HudScene hudScene, string who)
        {
            if (Instance is not { } pl) return;
            var movieClock = System.Diagnostics.Stopwatch.StartNew();
            await Until(() => pl.Movie.IsPlaying || movieClock.Elapsed.TotalSeconds > 10, 60 * 20);
            // some openings chain a second movie after the first: skipped until none plays for a while
            for (int round = 0; round < 4 && pl.Movie.IsPlaying; round++)
            {
                int movieId = pl.Movie.CutSceneId;
                hudScene.Escape();
                await Until(() => hudScene.ShownBoxScripted() != null, 60 * 3); await Frames(45);
                var ask = hudScene.ShownBoxScripted();
                bool answered = ask != null && hudScene.BagBoxAnswerScripted(ask, 0, ask.Extra ?? "");
                GD.Print($"live: {who}: opening movie {movieId} skip box {(answered ? "answered" : "not shown")}");
                await Until(() => !pl.Movie.IsPlaying, 60 * 15);
                await Frames(180);
            }
        }
        await Until(() => tree.CurrentScene?.SceneFilePath == GameFlow.LoginScene); await Frames(30);
        if (!GameFlow.PassportStart) UiBridge.Raise(UILoginDialogContract.Movie, UILoginDialogContract.ToHost.OnConnect);   // the ticket's start connects by itself
        ulong lobbyMs = Time.GetTicksMsec(), lobbyFrames = Engine.GetProcessFrames();
        await Until(() => flow.Current == GameFlow.State.Lobby && tree.CurrentScene?.SceneFilePath == GameFlow.LobbyScene, 600); await Frames(30);
        GD.Print($"live: the character list took {Time.GetTicksMsec() - lobbyMs} ms, {Engine.GetProcessFrames() - lobbyFrames} frames");
        if (flow.Current != GameFlow.State.Lobby) { GD.PushWarning("live: no character list"); tree.Quit(1); return; }
        // MS2_LIVE_TURN=<dir> (MS2_LIVE_TURN_STOP=1 leaves after the create page): a right-button drag over the preview character through the viewport (GitHub issue #54), at the
        // creation page (when MS2_LIVE_CREATE makes a character) and at the select screen: a shot before, 10 pixels a frame
        // to the right with a shot at every 100 pixels, the release and a shot 30 frames after; the preview's yaw is printed
        async Task TurnDrag(string dir, string prefix)
        {
            DirAccess.MakeDirRecursiveAbsolute(dir);
            void Shot(string name) => flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, prefix + name));
            float Yaw() => (tree.CurrentScene as Ui.LobbyFieldScene)?.PreviewYawDegrees ?? float.NaN;
            // the sampled cursor-over-UI flag over a grid of points (FUN_1418de260 gates the press on it): the press goes
            // to the open point nearest the middle, and a press at the flagged point nearest the middle must not turn
            // the UI movie samples the viewport's mouse position (CUIService::FUN_141aec760), which a parsed event does not move:
            // the pointer is warped as well
            void Pointer(Vector2 at0) { Input.WarpMouse(at0); Input.ParseInputEvent(new InputEventMouseMotion { Position = at0, GlobalPosition = at0 }); }
            var sz = flow.GetViewport().GetVisibleRect().Size;
            Vector2? open = null, panel = null;
            var grid = new System.Text.StringBuilder();
            for (int gy = 1; gy < 8; gy++)
            {
                for (int gx = 1; gx < 10; gx++)
                {
                    var gp = new Vector2(sz.X * gx / 10f, sz.Y * gy / 8f);
                    Pointer(gp);
                    await Frames(8);
                    bool over = Ui.As3View.AnyMouseOverUi(flow.GetViewport());
                    grid.Append(over ? '#' : '.');
                    var mid = sz / 2f;
                    if (over) { if (panel == null || gp.DistanceTo(mid) < panel.Value.DistanceTo(mid)) panel = gp; }
                    else if (open == null || gp.DistanceTo(mid) < open.Value.DistanceTo(mid)) open = gp;
                }
                grid.Append('\n');
            }
            GD.Print($"live: {prefix}cursor-over-UI flag grid ({sz.X}x{sz.Y}, # = set):\n{grid}live: {prefix}open point {open}, panel point {panel}");
            if (panel is { } pp)
            {
                float y0 = Yaw();
                Pointer(pp);
                await Frames(8);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = pp, GlobalPosition = pp });
                await Frames(2);
                int curDown = Ms2Godot.Ui.MouseCursorLayer.Cursor?.GetCursorType() ?? -1;
                var pm = pp + new Vector2(100, 0);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = pm, GlobalPosition = pm, Relative = new Vector2(100, 0) });
                await Frames(4);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = pm, GlobalPosition = pm });
                await Frames(4);
                GD.Print($"live: {prefix}press over the panel at {pp}, 100 px drag: yaw {y0:F2} -> {Yaw():F2}, cursor type while pressed {curDown} (client: plain hand, no turn)");
            }
            var at = open ?? new Vector2(500, 400);
            Pointer(at);
            await Frames(8);
            Shot("turn_000.png");
            // the cursor movie's type (0 hand, 4 rotate): hover, a left-button drag (the client sets no cursor), the right press and release
            int Cur() => Ms2Godot.Ui.MouseCursorLayer.Cursor?.GetCursorType() ?? -1;
            GD.Print($"live: {prefix}turn start yaw {Yaw():F2}, cursor type on hover {Cur()}");
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
            await Frames(2);
            var lm = at + new Vector2(60, 0);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = lm, GlobalPosition = lm, Relative = new Vector2(60, 0), ButtonMask = MouseButtonMask.Left });
            await Frames(4);
            Shot("turn_leftdrag.png");
            GD.Print($"live: {prefix}left drag: cursor type {Cur()}, yaw {Yaw():F2}");
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = lm, GlobalPosition = lm });
            await Frames(4);
            Pointer(at);
            await Frames(8);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = at, GlobalPosition = at });
            await Frames(2);
            GD.Print($"live: {prefix}right press: cursor type {Cur()}");
            for (int x = 10; x <= 460; x += 10)
            {
                var p = at + new Vector2(x, 0);
                Input.WarpMouse(p);   // the UI's over-UI flag samples the viewport mouse, which a parsed event alone does not move
                Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = new Vector2(10, 0) });
                await Frames(2);
                if (x % 100 == 0) { Shot($"turn_{x:D3}.png"); GD.Print($"live: {prefix}turn {x} px yaw {Yaw():F2}"); }
            }
            // the client's release is 60 px from the press, on the scene (sweeps charselect/charcreate): release at that point
            var end = at + new Vector2(60, 0);
            Pointer(end);
            await Frames(4);
            bool endOverUi = Ui.As3View.AnyMouseOverUi(flow.GetViewport());
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = end, GlobalPosition = end });
            await Frames(30);
            Shot("turn_released.png");
            GD.Print($"live: {prefix}turn released at {end} (over UI {endOverUi}) yaw {Yaw():F2}, cursor type {Cur()}");
            // a right release over the dialog panel: the client returns before ChangeType(0) (vfunc_35, the gate) and keeps the rotate arrow
            if (panel is { } rp)
            {
                Pointer(at);
                await Frames(8);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = at, GlobalPosition = at });
                await Frames(2);
                float yd = Yaw();
                Input.WarpMouse(rp);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = rp, GlobalPosition = rp, Relative = rp - at });
                await Frames(8);
                Shot("turn_overpanel.png");
                int curOn = Cur();
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = rp, GlobalPosition = rp });
                await Frames(30);
                Shot("turn_overpanel_released.png");
                GD.Print($"live: {prefix}press on the scene, release over the panel at {rp}: cursor type before the release {curOn}, after {Cur()}, yaw {yd:F2} -> {Yaw():F2}");
                Pointer(at);   // reset: a right click on the scene ends any stuck drag and sends the hand
                await Frames(8);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = at, GlobalPosition = at });
                await Frames(2);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = at, GlobalPosition = at });
                await Frames(4);
                GD.Print($"live: {prefix}after the reset click on the scene: cursor type {Cur()}");
            }
        }
        string turnShots = TestHooks.Env(Hook.LIVE_TURN);
        string newName = TestHooks.Env(Hook.LIVE_CREATE);   // create this character first (slice 6), then enter with it
        if (!string.IsNullOrEmpty(newName))
        {
            UiBridge.Raise(UICharacterListDialogContract.Movie, UICharacterListDialogContract.ToHost.OnCreatePC);
            await Until(() => flow.Current == GameFlow.State.Create && tree.CurrentScene?.SceneFilePath == GameFlow.CreateScene, 600); await Frames(120);
            int before = Session.List().Count;
            // MS2_LIVE_CREATE_JOB=<job code>: GameFlow opens the page on that job already (KeepJob); the tab is clicked only
            // when the page shows another job, and a page that still shows another job after the clicks stops the run
            if (int.TryParse(TestHooks.Env(Hook.LIVE_CREATE_JOB), out int createJob))
            {
                int shown = Ms2Godot.Ui.Create.CharacterCreateScene.ShownJobScripted;
                for (int tries = 1; tries <= 6 && shown != createJob; tries++)
                {
                    GD.Print($"live: create page shows job {shown}, job {createJob} tab (try {tries}): {(Ms2Godot.Ui.Create.CharacterCreateScene.PickJobTabScripted(createJob) ? "clicked" : "none")}");
                    await Frames(60);
                    shown = Ms2Godot.Ui.Create.CharacterCreateScene.ShownJobScripted;
                }
                if (shown != createJob) { GD.PushWarning($"live: create page shows job {shown}, not {createJob}"); tree.Quit(1); return; }
                GD.Print($"live: create page shows job {createJob}");
            }
            Ms2Godot.Ui.Create.CharacterCreateScene.PickJobScripted();
            await Frames(10); await Until(() => Ms2Godot.Ui.Create.CharacterCreateScene.OnCreatePage, 600); await Frames(60);
            // the Create button sends the tab bar's selected job (onClickCreate), not the shown one: the look page has to be on it too
            if (createJob != 0 && Ms2Godot.Ui.Create.CharacterCreateScene.CreateJobScripted != createJob)
            { GD.PushWarning($"live: create look page is on job {Ms2Godot.Ui.Create.CharacterCreateScene.CreateJobScripted}, not {createJob}"); tree.Quit(1); return; }
            if (!string.IsNullOrEmpty(turnShots)) await TurnDrag(turnShots, "create_");
            // MS2_LIVE_TURN_STOP=1: leave after the create page's turn, no character is created
            if (!string.IsNullOrEmpty(turnShots) && TestHooks.Env(Hook.LIVE_TURN_STOP) == "1") { GD.Print("live: create turn run done"); tree.Quit(0); return; }
            if (TestHooks.Env(Hook.LIVE_CREATE_GUIDE) == "1")   // the creation guide movie: up on its own for an account with no character, else the guide button; shot, then Esc closes it
            {
                bool auto = Ms2Godot.Ui.Create.CharacterCreateScene.GuideMovieOpenScripted;
                if (auto) GD.Print("live: create guide movie opened on its own (no character on the account)");
                bool up = auto || Ms2Godot.Ui.Create.CharacterCreateScene.ClickGuideScripted();
                await Frames(120);
                up = Ms2Godot.Ui.Create.CharacterCreateScene.GuideMovieOpenScripted;
                GD.Print($"live: create guide movie up {up}");
                if (TestHooks.Env(Hook.LIVE_CREATE_SHOTS) is { Length: > 0 } gShots)
                {
                    DirAccess.MakeDirRecursiveAbsolute(gShots);
                    flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(gShots, "create_guide_movie.png"));
                }
                bool esc = Ms2Godot.Ui.Create.CharacterCreateScene.EscapeGuideScripted();
                await Frames(60);
                GD.Print($"live: create guide movie Esc handled {esc}, up after {Ms2Godot.Ui.Create.CharacterCreateScene.GuideMovieOpenScripted}");
            }
            // MS2_LIVE_CREATE_DRAGS=<dir>: a makeup and a hair's tail are dragged on the character first, with pictures
            if (TestHooks.Env(Hook.LIVE_CREATE_DRAGS) is { Length: > 0 } dragDir) await Ms2Godot.Ui.Create.CharacterCreateScene.DragPartsScripted(dragDir);
            Ms2Godot.Ui.Create.CharacterCreateScene.ConfirmScripted(newName);
            await Until(() => flow.Current == GameFlow.State.Lobby && Session.List().Count > before, 600); await Frames(60);
            if (Session.List().Count <= before) { GD.PushWarning("live: create did not add a character"); tree.Quit(1); return; }
            // the new character's picture (FUN_141880600's upload, then the login server's Ugc answer) and its download
            var made = Session.List().Last();
            await Until(() => !string.IsNullOrEmpty(made.Picture) && ProfileImageService.Images.Exists(ProfileImages.FileName(made.Picture)), 900); await Frames(60);
            GD.Print($"live: new character {made.User.CharacterId} picture '{made.Picture}'");
            // MS2_LIVE_CREATE_SHOTS=<dir>: the list with the new character's row (create_list.png)
            if (TestHooks.Env(Hook.LIVE_CREATE_SHOTS) is { Length: > 0 } listShots)
            {
                DirAccess.MakeDirRecursiveAbsolute(listShots);
                flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(listShots, "create_list.png"));
            }
        }
        if (TestHooks.Env(Hook.LIVE_DELETE) == "1")   // delete the last character through the dialog's OnDeletePC, then stop
        {
            int n0 = Session.List().Count;
            // MS2_LIVE_DELETE_NAME: that character instead of the last; a name that is not on the list deletes nobody
            string wanted = TestHooks.Env(Hook.LIVE_DELETE_NAME);
            int at = Ms2.Ui.ScriptedDelete.Row(Session.List().ConvertAll(c => c.User.Name), wanted);
            if (at < 0) { GD.PrintErr($"live: delete run failed: '{wanted}' is not on the list of {n0}, nobody is deleted"); tree.Quit(1); return; }
            string victim = Session.List()[at].User.Name;
            // the row is selected as a click selects it: the box's answer compares the typed name with the previewed character's
            // (UICharacterListDialog::OnMessage), which follows the list's own selection and not Session.SelectedIndex
            bool ListTakesInput() => tree.CurrentScene is Ui.CharacterListScene { ListReady: true } && Ms2.Ui.Hud.MessageBoxQueue.IsIdle;
            await Until(ListTakesInput, 1800);
            // asked anew each time: a row whose character stands in another select field loads that field, with a new list scene
            int MovieRow() => (tree.CurrentScene as Ui.CharacterListScene)?.ListIndex ?? -1;
            void ClickRow(int row) => (tree.CurrentScene as Ui.CharacterListScene)?.SelectRow(row);
            if (tree.CurrentScene is not Ui.CharacterListScene) { GD.Print("live: delete run failed: no character list"); tree.Quit(1); return; }
            // the list builds renderers only for the server's row count: a far row of an account with more characters has none,
            // and a click there moves the list's mark without selecting anybody (movie row 57, dialog row 0), so the rows grow first
            if (tree.CurrentScene is Ui.CharacterListScene { Controller: { } shown }
                && Ms2.Ui.ScriptedDelete.RowsToShow(at, shown.CharacterRows, shown.Characters.Count) is var rowsWanted && rowsWanted != shown.CharacterRows)
            {
                shown.CharacterRows = rowsWanted;
                shown.RefreshLobby();
                await Frames(10);
                await Until(ListTakesInput, 1800);
            }
            if (MovieRow() != at || Session.SelectedIndex != at)
            {
                if (MovieRow() == at) { ClickRow(-1); await Frames(5); }
                ClickRow(at);
                await Frames(10);
                await Until(ListTakesInput, 1800);
            }
            if (MovieRow() != at || Session.SelectedIndex != at)
            {
                GD.Print($"live: delete run failed: row {at} was not selected (movie row {MovieRow()}, dialog row {Session.SelectedIndex})");
                tree.Quit(1); return;
            }
            UiBridge.Raise(UICharacterListDialogContract.Movie, UICharacterListDialogContract.ToHost.OnDeletePC);
            await Until(() => MessageBoxLayer.Instance is { Shown: true }, 600);
            await Frames(30);   // the confirmation box: the checkbox, the character's name, OK
            MessageBoxLayer.Instance?.Tick(0);
            MessageBoxLayer.Instance?.Type(victim);
            await Frames(30);
            MessageBoxLayer.Instance?.Click(0);
            await Until(() => Session.List().Count < n0 || !Ms2.Ui.Hud.MessageBoxQueue.IsIdle, 600); await Frames(60);
            if (Ms2.Ui.Hud.MessageBoxQueue.Current() is { } refusal) GD.Print($"live: delete run: the client says '{refusal.Msg}'");
            bool gone = Session.List().Count == n0 - 1 && flow.Current == GameFlow.State.Lobby;
            GD.Print(gone ? $"live: delete run done, {n0} -> {Session.List().Count}" : "live: delete run failed");
            tree.Quit(gone ? 0 : 1); return;
        }
        // MS2_LIVE_CHAR: enter with this character name, "@last" the last row, "@selected" the row the list selected
        // (the saved CharSN, uicharacterlistdialog.cpp:1365); default the first
        string pick = TestHooks.Env(Hook.LIVE_CHAR);
        int dialogRow = -1;
        if (pick == "@selected")   // as a player: Start once the dialog takes input (after the select scene's fade-in)
        {
            await Until(() => tree.CurrentScene is Ui.CharacterListScene { Controller: { Host.Entity: not null } d } && d.InputOn, 1800);
            if (tree.CurrentScene is Ui.CharacterListScene { Controller: { Host.Entity: not null } dl }) dialogRow = dl.ListIndex;
        }
        if (!string.IsNullOrEmpty(turnShots))
        {
            await Until(() => tree.CurrentScene is Ui.CharacterListScene { Controller: { Host.Entity: not null } d } && d.InputOn, 1800); await Frames(60);
            await TurnDrag(turnShots, "select_");
            GD.Print("live: turn run done");
            tree.Quit(0); return;
        }
        var listed = Session.List();
        var selectedRow = Session.SelectedIndex >= 0 && Session.SelectedIndex < listed.Count ? listed[Session.SelectedIndex] : null;
        GD.Print($"live: the list selected row {Session.SelectedIndex} of {listed.Count} (dialog row {dialogRow}), character {selectedRow?.User.CharacterId}; saved CharSN {GameOptions.Current.ConnectOption.CharSN}");
        var first = newName != null && newName != "" ? listed.Last()
            : pick == "@last" ? listed.LastOrDefault() : pick == "@selected" ? selectedRow
            : !string.IsNullOrEmpty(pick) ? listed.FirstOrDefault(c => c.User.Name == pick) : listed.FirstOrDefault();
        if (first == null) { GD.PushWarning("live: no character"); tree.Quit(1); return; }
        // MS2_LIVE_LANGUAGE=<index>: chosen as the option window's save does and the start pressed at once, so the entry waits for the
        // language's tables with the server connected
        if (int.TryParse(TestHooks.Env(Hook.LIVE_LANGUAGE), out int liveLanguage))
        {
            bool taken = GameOptions.SwitchLanguageLater(liveLanguage);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var built = GameOptions.PendingLanguageTables();
            GD.Print($"live: language {GameOptions.Language} -> {liveLanguage}: {(taken ? "waits" : "not offered")}, tables {(built == null ? "none" : built.IsCompleted ? "current" : "being built")}");
            async void TellEnd() { await built; GD.Print($"live: the language's tables ended after {clock.ElapsedMilliseconds} ms"); }
            if (built != null) TellEnd();
        }
        if (TestHooks.Env(Hook.LIVE_CREATE_DRAGS) != null)   // set at a later login too: where the server says the parts are
            foreach (var item in first.Equips)
                if (item.Appearance is { Length: > 0 } floats) GD.Print($"live: {item.Slot} {item.Id} at [{string.Join(" ", floats.Select(f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)))}]");
        UiBridge.Raise(UICharacterListDialogContract.Movie, UICharacterListDialogContract.ToHost.OnGameStart, first.User.CharacterId.ToString());
        await Until(() => flow.Current == GameFlow.State.Game);
        // MS2_LIVE_HOLD: seconds to stay in the field (a movement script runs meanwhile)
        int hold = int.TryParse(TestHooks.Env(Hook.LIVE_HOLD), out var hs) ? hs : 2;
        // MS2_LIVE_PROFILE_SHOTS=<dir>: the profile picture's upload through the character window and the upload dialog
        // (0x4e56): MS2_LIVE_PROFILE_IMAGE (a PNG, DDS or JPEG) copied into the upload folder as a player would, the window's
        // picture clicked, the dialog's first thumbnail clicked (the preview), Upload, the terms box agreed; shots of each
        // step and of the window once the own picture came back
        string profileShots = TestHooks.Env(Hook.LIVE_PROFILE_SHOTS);
        if (!string.IsNullOrEmpty(profileShots) && tree.CurrentScene is Ui.HudScene hud)
        {
            DirAccess.MakeDirRecursiveAbsolute(profileShots);
            void Shot(string name) { flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(profileShots, name)); GD.Print("live: shot " + name); }
            string image = TestHooks.Env(Hook.LIVE_PROFILE_IMAGE);
            if (!string.IsNullOrEmpty(image) && System.IO.File.Exists(image))
            {
                string to = UgcFileService.Global(Ms2.Ui.Hud.UgcManager.ImageFolder + "\\" + System.IO.Path.GetFileName(image));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
                System.IO.File.Copy(image, to, true);
            }
            await Frames(240);
            await SkipOpeningMovie(hud, "profile");
            hud.ClickChangeProfile();       // the window opens
            await Frames(120);
            Shot("profile_before.png");
            hud.ClickChangeProfile();       // its picture: the upload dialog
            await Until(() => hud.UploadDialog != null, 600); await Frames(120);
            Shot("profile_dialog.png");
            GD.Print($"live: upload dialog lists {hud.UploadDialog?.Manager.FileCount} file(s) in {UgcFileService.Global(Ms2.Ui.Hud.UgcManager.ImageFolder, true)}");
            hud.ClickUploadDialog("m_imageList", 0.125, 0.125);     // the first thumbnail: OnPreview
            await Frames(60);
            Shot("profile_preview.png");
            hud.ClickUploadDialog("m_btnUpload");                   // OnUpload: the terms box
            await Frames(60);
            Shot("profile_terms.png");
            bool back = false;
            void Seen(long id, string key) { if (id == Instance?.CharacterId && !string.IsNullOrEmpty(key)) back = true; }
            ProfileImageService.Images.Arrived += Seen;     // the download of the new picture finished
            MessageBoxLayer.Instance?.Tick(0);
            await Frames(10);
            MessageBoxLayer.Instance?.Click(0);
            await Until(() => back, 60 * 20);
            ProfileImageService.Images.Arrived -= Seen;
            GD.Print(back ? "live: own profile picture came back" : "live: no profile picture came back");
            await Frames(60);
            Shot("profile_after.png");
        }
        // MS2_LIVE_MAIL_SHOTS=<dir>: the mail list opened as O does; on each tab (MS2_LIVE_MAIL_TABS, default "0,1": 0 the
        // system mails, 1 the player mails) the list is shot, its first row clicked (the read), the take (the page's button;
        // on tab 1 the row's check mark, Collect and the box's OK), then the page's remove button and the box's OK, with a
        // shot after each as mail_<tab>_<step>.png. MS2_LIVE_MAIL_STEPS=list stops each tab at its list shot (no read, take or
        // remove request is sent); =read stops after the read shot (the page stays open for the debug endpoint)
        string mailShots = TestHooks.Env(Hook.LIVE_MAIL_SHOTS);
        if (!string.IsNullOrEmpty(mailShots) && tree.CurrentScene is Ui.HudScene mailHud)
        {
            DirAccess.MakeDirRecursiveAbsolute(mailShots);
            void Shot(string name) { flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(mailShots, name)); GD.Print("live: shot " + name); }
            await Frames(240);
            await SkipOpeningMovie(mailHud, "mail");
            // MS2_LIVE_MAIL_WARP=<map>: the GM warp line first (the opening maps do not open the mail list), then until the
            // field's entry (at most 20 s); the mail list opens on the HUD of the new field
            if (TestHooks.Env(Hook.LIVE_MAIL_WARP) is { Length: > 0 } mailWarp)
            {
                int was = Instance?.FieldId ?? 0;
                GD.Print($"live: mail: /warp {mailWarp} {(mailHud.SubmitChatLine("/warp " + mailWarp) ? "sent" : "no chat window")}");
                await Until(() => Instance == null || (Instance.FieldId ?? was) != was, 60 * 20);
                await Until(() => tree.CurrentScene is Ui.HudScene h && h != mailHud, 60 * 20);
                await Frames(300);
                GD.Print($"live: mail: field {Instance?.FieldId}");
                if (tree.CurrentScene is Ui.HudScene warped) mailHud = warped;
            }
            mailHud.OpenMailScripted();
            await Until(() => mailHud.MailList != null, 600); await Frames(180);
            Shot("mail_open.png");
            string tabs = TestHooks.Env(Hook.LIVE_MAIL_TABS);
            foreach (var tab in (string.IsNullOrEmpty(tabs) ? "0,1" : tabs).Split(','))
            {
                bool Step(string what, params string[] path)
                {
                    bool hit = mailHud.ClickMail(path);
                    GD.Print($"live: mail tab {tab} {what}: {(hit ? "clicked" : "not there")}");
                    return hit;
                }
                int before = Instance?.Mails.Mails.Count ?? 0;
                Step("tab", "m_tab", "tab:" + tab);
                await Frames(120);
                Shot($"mail_{tab}_list.png");
                if (TestHooks.Env(Hook.LIVE_MAIL_STEPS) == "list") continue;
                if (!Step("row", "m_list", "row:0")) continue;
                await Frames(120);
                Shot($"mail_{tab}_read.png");
                if (TestHooks.Env(Hook.LIVE_MAIL_STEPS) == "read") continue;
                if (tab == "1")
                {
                    // the player mails' page button is the reply: the take is the row's check mark, the list's Collect
                    // (onReceiveList) and its box's OK
                    Step("check", "m_list", "row:0", "m_checkbox");
                    await Frames(30);
                    Step("collect", "m_receiveAll");
                    await Frames(60);
                    Shot($"mail_{tab}_take_box.png");
                    MessageBoxLayer.Instance?.Click(0);
                }
                else Step("take", "m_contents", "#0", "ok");
                await Frames(180);
                Shot($"mail_{tab}_take.png");
                if (!Step("remove", "m_contents", "#0", "remove")) continue;
                await Frames(60);
                Shot($"mail_{tab}_remove_box.png");
                MessageBoxLayer.Instance?.Click(0);
                await Until(() => (Instance?.Mails.Mails.Count ?? 0) < before, 60 * 5); await Frames(120);
                GD.Print($"live: mail tab {tab}: {before} -> {Instance?.Mails.Mails.Count} mails");
                Shot($"mail_{tab}_removed.png");
            }
        }
        // MS2_LIVE_FPS_SHOTS=<dir>: the upper HUD and the frame rate dialog (UIPerformanceDialog). The HUD is shot as it comes
        // up (fps_entry.png: the version field, and the dialog when the options file has it saved on), then the options'
        // Apply with the frame rate on and off (fps_option_on / _off), then left Ctrl+P twice as key events (fps_key_on / _off).
        string fpsShots = TestHooks.Env(Hook.LIVE_FPS_SHOTS);
        if (!string.IsNullOrEmpty(fpsShots) && tree.CurrentScene is Ui.HudScene fpsHud)
        {
            DirAccess.MakeDirRecursiveAbsolute(fpsShots);
            void Shot(string name) { flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(fpsShots, name)); GD.Print("live: shot " + name); }
            void PressKey(Godot.Key key, bool pressed) =>
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Location = key == Godot.Key.Ctrl ? KeyLocation.Left : KeyLocation.Unspecified, Pressed = pressed, CtrlPressed = true });
            await Frames(240);
            GD.Print($"live: fps entry: {fpsHud.PerformanceText()}");
            Shot("fps_entry.png");
            GD.Print($"live: fps option on: open {fpsHud.PerformanceShowScripted(true)}");
            await Frames(150); GD.Print($"live: fps line: {fpsHud.PerformanceText()}");
            await Frames(90); GD.Print($"live: fps line: {fpsHud.PerformanceText()}");
            Shot("fps_option_on.png");
            GD.Print($"live: fps option off: open {fpsHud.PerformanceShowScripted(false)}");
            await Frames(60);
            Shot("fps_option_off.png");
            PressKey(Godot.Key.Ctrl, true); await Frames(2); PressKey(Godot.Key.P, true); await Frames(2); PressKey(Godot.Key.P, false);
            await Frames(150); GD.Print($"live: fps ctrl+p: {fpsHud.PerformanceText()}");
            Shot("fps_key_on.png");
            PressKey(Godot.Key.P, true); await Frames(2); PressKey(Godot.Key.P, false); await Frames(2); PressKey(Godot.Key.Ctrl, false);
            await Frames(60); GD.Print($"live: fps ctrl+p again: {fpsHud.PerformanceText()}");
            Shot("fps_key_off.png");
        }
#if MS2_TESTHOOKS
        await CombatRun(flow, Frames, async (c, max) => await Until(c, max));   // the live combat steps (LiveSession.Combat.cs)
#endif
        // MS2_LIVE_PREVIEW_SHOTS=<dir>: the model previews. MS2_LIVE_PREVIEW_CMDS ("line|line") goes out through the chat
        // window first (the GM item and currency commands the later steps need). MS2_LIVE_PREVIEW_PET=<pet item id>: that item
        // given and used (the summon), the own pet window opened (PetInfoPreview's model), the avatar's mouse calls (a right-button drag
        // to the right, two wheel steps in) as the movie makes them, then the collect tab (TabContentsPetCollect's model), with
        // the model, distance and yaw printed and a shot after each. MS2_LIVE_PREVIEW_UGC=1: the item design dialog opened
        // and each model radio (OnChangeModel 0..4) picked, a shot of each.
        string previewShots = TestHooks.Env(Hook.LIVE_PREVIEW_SHOTS);
        if (!string.IsNullOrEmpty(previewShots) && tree.CurrentScene is Ui.HudScene pvHud)
        {
            DirAccess.MakeDirRecursiveAbsolute(previewShots);
            void Shot(string name) { flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(previewShots, name)); GD.Print("live: shot " + name); }
            await Frames(240);
            foreach (var line in (TestHooks.Env(Hook.LIVE_PREVIEW_CMDS) ?? "").Split('|', System.StringSplitOptions.RemoveEmptyEntries))
            {
                GD.Print($"live: preview cmd {line}: {(pvHud.SubmitChatLine(line) ? "sent" : "no chat window")}");
                await Frames(90);
            }
            if (int.TryParse(TestHooks.Env(Hook.LIVE_PREVIEW_PET), out int petItem) && Instance is { } pvLive)
            {
                int had = pvLive.Items.All.Count(e => e.Id == petItem);
                GD.Print($"live: preview pet give {petItem}: {(pvHud.SubmitChatLine($"/item {petItem}") ? "sent" : "no chat window")}");
                await Until(() => pvLive.Items.All.Count(e => e.Id == petItem) > had, 60 * 10); await Frames(30);
                long uid = -1;
                for (int i = 0; i < 40 && uid <= 0; i++) { uid = pvHud.UseItemScripted(petItem); if (uid <= 0) await Frames(15); }
                GD.Print($"live: preview pet use {petItem}: uid {uid} ({pvHud.UseItemWhy})");
                await Until(() => pvHud.ShownBoxScripted() != null || pvLive.SummonedPetUid != 0, 60 * 3);
                if (pvHud.ShownBoxScripted() is { } bindBox)     // an unbound pet asks before the summon binds it (BindConfirm)
                    GD.Print($"live: preview pet bind box \"{bindBox.Msg}\" yes: {(pvHud.BagBoxAnswerScripted(bindBox, 0, bindBox.Extra ?? "") ? "answered" : "no box")}");
                await Until(() => pvLive.SummonedPetUid != 0, 60 * 10); await Frames(60);
                GD.Print($"live: preview pet summoned {pvLive.SummonedPetUid}");
                if (pvHud.PetSystemScripted() == null) pvHud.PetSystemToggleScripted();
                await Until(() => pvHud.PetPreviewScripted() is { Model: not 0 }, 60 * 10); await Frames(120);
                GD.Print($"live: preview pet info: window {pvHud.PetSystemScripted()?.ToString() ?? "closed"} view {pvHud.PetPreviewScripted()?.ToString() ?? "none"}");
                Shot("preview_pet_info.png");
                pvHud.PetSystemCallbackScripted("OnAvatarMouseDown", 1);     // the right button: the turn mode
                for (int i = 0; i < 10; i++) { pvHud.PetSystemCallbackScripted("OnAvatarMouseMove", 8, 0, 1); await Frames(2); }
                pvHud.PetSystemCallbackScripted("OnAvatarMouseWheel", 1);
                await Frames(30);
                pvHud.PetSystemCallbackScripted("OnAvatarMouseWheel", 1);
                await Frames(90);
                GD.Print($"live: preview pet turned: view {pvHud.PetPreviewScripted()?.ToString() ?? "none"}");
                Shot("preview_pet_turned.png");
                pvHud.PetCollectScripted(1);
                await Frames(120);
                GD.Print($"live: preview pet collect card: {pvHud.PetSystemCallbackScripted("OnCollectAvatar", petItem)}");   // a card's click
                await Frames(180);
                GD.Print($"live: preview pet collect: view {pvHud.PetPreviewScripted()?.ToString() ?? "none"}");
                Shot("preview_pet_collect.png");
                if (pvHud.PetSystemScripted() != null) pvHud.PetSystemToggleScripted();
                await Frames(60);
            }
            if (TestHooks.Env(Hook.LIVE_PREVIEW_UGC) == "1")
            {
                var ugc = pvHud.OpenUgcItemEdit();
                await Until(() => pvHud.UgcItemEditView != null, 600); await Frames(120);
                GD.Print($"live: preview ugc dialog {(ugc != null ? "open" : "NOT OPEN")}, model {ugc?.ModelIndex}, view {(pvHud.UgcItemEditView != null ? "made" : "none")}");
                Shot("preview_ugc_open.png");
                for (int model = 0; model < 5 && ugc != null; model++)
                {
                    ugc.OnCallback("OnChangeModel", new object[] { model });
                    await Frames(90);
                    GD.Print($"live: preview ugc model {model}: index {ugc.ModelIndex}, angle {ugc.StartAngle(model)}, pc view shown {pvHud.UgcItemEditView?.ModelShown.ToString() ?? "none"}");
                    Shot($"preview_ugc_model_{model}.png");
                }
                ugc?.Close();
                await Frames(60);
            }
        }
        // MS2_LIVE_GUILD_SHOTS=<dir> with MS2_LIVE_GUILD_STEP: one scripted step of the guild dialog against the live
        // server, each with its shots. create: the Create page's button, the name (MS2_LIVE_GUILD_NAME) into the box, the
        // box's OK, the created box's OK. apply: the Join page's first row's join. accept: the accept page's first row's
        // accept; accept:<name>: that applicant's row's accept. look: the Info and Member pages. checkin: the attend button, then the Info and Skill pages. leave / break:
        // the Info page's button, the box's OK. mark: the guild mark upload. poster: the guild house poster upload; posterseen: a member sees it after entering the house. Steps joined with "+" run in order
        // ("create+mark+break").
        string guildShots = TestHooks.Env(Hook.LIVE_GUILD_SHOTS);
        if (!string.IsNullOrEmpty(guildShots) && tree.CurrentScene is Ui.HudScene guildHud)
        {
            DirAccess.MakeDirRecursiveAbsolute(guildShots);
            void Shot(string name) { flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(guildShots, name)); GD.Print("live: shot " + name); }
            async Task<bool> BoxUp(int max = 60 * 10)
            {
                for (int i = 0; i < max; i++) { if (MessageBoxLayer.Instance?.Shown ?? false) return true; await Frames(1); }
                return false;
            }
            string[] guildSteps = (TestHooks.Env(Hook.LIVE_GUILD_STEP) ?? "").Split('+');
            string step0 = guildSteps[0];
            await Frames(240);
            // MS2_LIVE_TAG_WATCH=<seconds> (with MS2_LIVE_TAG_NAMES=<name>,...): the own tag's guild line and those players'
            // printed and shot on every change while the step runs, then until the seconds are up
            Task tagWatch = Task.CompletedTask;
            if (int.TryParse(TestHooks.Env(Hook.LIVE_TAG_WATCH), out int watchSeconds) && watchSeconds > 0)
            {
                var names = (TestHooks.Env(Hook.LIVE_TAG_NAMES) ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries);
                async Task WatchTags()
                {
                    string last = null; int shots = 0;
                    ulong end = Time.GetTicksMsec() + (ulong)watchSeconds * 1000;
                    while (Time.GetTicksMsec() < end && IsInstanceValid(guildHud))
                    {
                        string now = $"own '{guildHud.OwnTagGuildScripted}'" + string.Concat(names.Select(n => $", {n} '{Instance?.RemoteTagGuild(n) ?? "(not here)"}'"));
                        if (now != last) { last = now; GD.Print("live: tags " + now); await Frames(20); Shot($"tags_{++shots}.png"); }
                        await Frames(15);
                    }
                }
                tagWatch = WatchTags();
            }
            bool tagStep = step0 == "idle" || step0.StartsWith("tagraw:");   // no guild window: the tags only
            if (step0.StartsWith("tagraw:"))   // tagraw:<mode>:<name>:<guild>;...: Guild packets by the debug packet command, 5 s apart
            {
                await Frames(300);
                foreach (var one in step0.Substring(7).Split(';'))
                {
                    var a = one.Split(':');
                    string bytes = Instance?.GuildTagBytes(System.Convert.ToByte(a[0], 16), a.Length > 1 ? a[1] : "", a.Length > 2 ? a[2] : "");
                    GD.Print($"live: guild tag packet {a[0]} sent {guildHud.SubmitChatLine("/debug packet " + bytes)}");
                    await Frames(300);
                }
            }
            if (!tagStep) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }
            foreach (string step in guildSteps)
            switch (tagStep ? "" : step.StartsWith("accept:") ? "accept" : step)
            {
                case "create":
                {
                    if (Instance?.Guilds.InGuild == true) { GD.Print("live: guild create: already in a guild, skipped"); break; }
                    if (guildHud.ShownBoxScripted() != null) { MessageBoxLayer.Instance?.Click(0); await Frames(30); }   // the empty search's notice
                    Shot("guild_before.png");
                    guildHud.GuildDialog.OpenCategoryPage("Create");
                    await Frames(120);
                    Shot("guild_create_page.png");
                    GD.Print($"live: guild create page button {(guildHud.ClickGuild(guildHud.GuildDialog.CreatePage, "m_createGuildButton") ? "clicked" : "not there")}");
                    await Frames(60);
                    await BoxUp();
                    MessageBoxLayer.Instance?.Type(TestHooks.Env(Hook.LIVE_GUILD_NAME) ?? "");
                    await Frames(30);
                    Shot("guild_create_box.png");
                    MessageBoxLayer.Instance?.Click(0);
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 20);
                    await Frames(60);
                    await BoxUp();
                    Shot("guild_created_box.png");
                    MessageBoxLayer.Instance?.Click(0);       // the created box's OK
                    await Frames(60);
                    Shot("guild_created.png");
                    break;
                }
                case "apply":
                {
                    await Until(() => Instance?.Guilds.SearchResults.Count > 0, 60 * 20); await Frames(120);
                    Shot("guild_search_list.png");
                    // the row of the guild this run made (MS2_LIVE_GUILD_NAME) when the list has it, else the first
                    var found = Instance?.Guilds.SearchResults;
                    int at = 0;
                    for (int i = 0; found != null && i < found.Count; i++) if (found[i].Name == TestHooks.Env(Hook.LIVE_GUILD_NAME)) { at = i; break; }
                    GD.Print($"live: guild search {(found?.Count ?? 0)} result(s), join row {at} {(guildHud.ClickGuild(guildHud.GuildDialog.JoinPage, "m_searchGuild", "m_list", $"row:{at}", "m_joinButton") ? "clicked" : "not there")}");
                    await Until(() => Instance?.Guilds.MyRequests.Count > 0, 60 * 10); await Frames(120);
                    Shot("guild_applied.png");
                    break;
                }
                case "accept":
                {
                    // accept:<name> takes that applicant's row (its page shown first), so an older pending application in
                    // row 0 stays; a bare accept takes row 0.
                    string who = step.StartsWith("accept:") ? step["accept:".Length..] : null;
                    bool Pending() => who == null ? Instance?.Guilds.RequestsForGuild.Count > 0 : Instance?.Guilds.RequestsForGuild.Any(r => r?.Name == who) == true;
                    await Until(Pending, 60 * 240); await Frames(120);
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // joining a guild replaces the window
                    guildHud.GuildDialog.OpenCategoryPage("AcceptMember");
                    await Frames(180);
                    int row = who == null ? 0 : guildHud.GuildDialog.ShowAcceptRowOf(who);
                    await Frames(30);
                    Shot("guild_accept_list.png");
                    bool accepted = row >= 0 && guildHud.ClickGuild(guildHud.GuildDialog.AcceptRequestPage, "m_list", "row:" + row, "m_accept");
                    GD.Print($"live: guild accept row {row} {(accepted ? "clicked" : "not there")}");
                    await Until(() => !Pending(), 60 * 10); await Frames(120);
                    Shot("guild_accept_done.png");
                    guildHud.GuildDialog.OpenCategoryPage("Info");
                    await Frames(180);
                    Shot("guild_info_2.png");
                    guildHud.GuildDialog.OpenCategoryPage("Member");
                    await Frames(180);
                    Shot("guild_members_after_join.png");
                    break;
                }
                case "menuaccept":
                case "menuraw":
                {
                    // The game menu's guild count (UIGameMenuDialog::FUN_1419381c0, GetGuildNotificationCount) while the menu
                    // stays up. menuaccept: the first request accepted from the accept page, the server's 0x2f drops it.
                    // menuraw: a request arrives (0x2d) and is withdrawn (0x2e) by the server's debug packet command, for a
                    // server whose applications send neither.
                    var g = Instance?.Guilds;
                    void Count(string at) => GD.Print($"live: guild menu count {at} {g?.NotificationCount} (requests {g?.RequestsForGuild.Count}, check-in {g?.CanAttend})");
                    await Until(() => g?.InGuild ?? false, 60 * 10);
                    if (step == "menuaccept") await Until(() => g?.RequestsForGuild.Count > 0, 60 * 20);
                    await Frames(120);
                    // the HUD's per-frame call on the real server time: what N calls allocate
                    long a0 = System.GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 100_000; i++) g?.Update();
                    GD.Print($"live: guild Update {System.GC.GetAllocatedBytesForCurrentThread() - a0} B over 100000 calls (in a guild {g?.InGuild})");
                    Count("before");
                    Shot("menu_before.png");
                    if (step == "menuaccept")
                    {
                        if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // joining a guild replaces the window
                        guildHud.GuildDialog.OpenCategoryPage("AcceptMember");
                        await Frames(180);
                        GD.Print($"live: guild accept row {(guildHud.ClickGuild(guildHud.GuildDialog.AcceptRequestPage, "m_list", "row:0", "m_accept") ? "clicked" : "not there")}");
                        await Until(() => g?.RequestsForGuild.Count == 0, 60 * 10); await Frames(120);
                        Count("after");
                        Shot("menu_after.png");
                        break;
                    }
                    int n0 = g?.RequestsForGuild.Count ?? 0;
                    const long rawId = 7_700_000_001;
                    bool sent = guildHud.SubmitChatLine("/debug packet " + Instance.GuildRequestBytes(true, rawId, "Applicant", 10));
                    await Until(() => g?.RequestsForGuild.Count > n0, 60 * 10); await Frames(120);
                    Count($"after the arrival (sent {sent})");
                    Shot("menu_after.png");
                    sent = guildHud.SubmitChatLine("/debug packet " + Instance.GuildRequestBytes(false, rawId, "", 0));
                    await Until(() => g?.RequestsForGuild.Count == n0, 60 * 10); await Frames(120);
                    Count($"after the withdrawal (sent {sent})");
                    Shot("menu_withdrawn.png");
                    break;
                }
                case "look":
                {
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 10); await Frames(60);
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // joining a guild replaces the window
                    Shot("guild_info.png");
                    guildHud.GuildDialog.OpenCategoryPage("Member");
                    await Frames(180);
                    Shot("guild_members.png");
                    break;
                }
                case "checkin":
                {
                    // the root's m_attendButton (onClickAttend, SendGuildMode15); the server answers with the exp and the
                    // fund (modes 0x32 / 0x33), which redraw the Info page's level gauge and fund and the Skill page's fund
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 10);
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // joining a guild replaces the window
                    guildHud.GuildDialog.OpenCategoryPage("Info");
                    await Frames(180);
                    var gi = Instance?.Guilds.Info;
                    int exp0 = gi?.Exp ?? 0, fund0 = gi?.Fund ?? 0;
                    GD.Print($"live: guild checkin before exp {exp0} fund {fund0} level {Instance?.Guilds.GuildLevel}");
                    Shot("guild_checkin_before.png");
                    GD.Print($"live: guild attend button {(guildHud.ClickGuild(null, "m_attendButton") ? "clicked" : "not there")}");
                    await Until(() => Instance?.Guilds.Info is { } i && (i.Exp != exp0 || i.Fund != fund0), 60 * 20);
                    gi = Instance?.Guilds.Info;
                    GD.Print($"live: guild checkin after exp {gi?.Exp ?? 0} fund {gi?.Fund ?? 0} level {Instance?.Guilds.GuildLevel}");
                    await Frames(120);
                    Shot("guild_checkin_info.png");
                    guildHud.GuildDialog.OpenCategoryPage("Skill");
                    await Frames(180);
                    Shot("guild_checkin_skill.png");
                    break;
                }
                case "cardmaster":
                case "cardexpel":
                {
                    // the member page's change-master / expel entry (onChangeMaster / onExpelMember with another member's name):
                    // the box that opens shows that member's character card; cancelled after the shot
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }
                    string me = Instance?.Guilds.Me?.Name;
                    await Until(() => Instance?.Guilds.Info?.Members.Any(m => m.Name != me) ?? false, 60 * 60);
                    string other = Instance?.Guilds.Info?.Members.FirstOrDefault(m => m.Name != me)?.Name;
                    guildHud.GuildDialog.OpenCategoryPage("Member");
                    await Frames(180);
                    bool master = step == "cardmaster";
                    GD.Print($"live: guild {step} for {other}: {guildHud.GuildDialog.OnCallback(master ? "onChangeMaster" : "onExpelMember", new object[] { other })}");
                    await Frames(60);
                    await BoxUp();
                    Shot(master ? "guild_card_master.png" : "guild_card_expel.png");
                    MessageBoxLayer.Instance?.Click(1);
                    await Frames(60);
                    break;
                }
                case "searchmaster":
                {
                    // the join page's search list: the master's name opens the player menu (onSearchGuildMasterPopupMenu)
                    await Until(() => Instance?.Guilds.SearchResults.Count > 0, 60 * 20); await Frames(120);
                    string master = Instance?.Guilds.SearchResults[0].MasterName;
                    GD.Print($"live: guild searchmaster {master}: {guildHud.GuildDialog.OnCallback("onSearchGuildMasterPopupMenu", new object[] { 600.0, 300.0, master })}");
                    await Frames(60);
                    Shot("guild_search_master_menu.png");
                    break;
                }
                case "tooltip":
                {
                    // the Info page while a guild exp event runs (the level gauge's tooltip text with the bonus), then the events page
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 10);
                    await Until(() => Instance?.GuildEvents.ExpEventRunning == true, 60 * 30);
                    GD.Print($"live: guild exp event running {Instance?.GuildEvents.ExpEventRunning} rate {Instance?.GuildEvents.ExpRate}");
                    guildHud.GuildDialog.OpenCategoryPage("Info");
                    await Frames(180);
                    var tip = guildHud.GuildDialog.GetTooltip(new object[] { "m_guildLevelGauge" });
                    GD.Print($"live: guild gauge tooltip {(tip == null ? "none" : string.Join(" | ", tip.Select(kv => kv.Key + "=" + kv.Value)))}");
                    Shot("guild_info_expevent.png");
                    guildHud.GuildDialog.OpenCategoryPage("Event");
                    await Frames(180);
                    Shot("guild_events_page.png");
                    break;
                }
                case "useskill":
                {
                    // the personal skill page (MemberSkill) after the 24 h wait: the page, a personal skill used over the player's mesos,
                    // then the page again with the running skill's remaining time
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 10);
                    guildHud.GuildDialog.OpenCategoryPage("MemberSkill");
                    await Frames(180);
                    Shot("guild_personal_before.png");
                    var gb = Instance.Guilds;
                    int pid = gb.SkillTable?.PersonalSkillIds().FirstOrDefault(i => gb.SkillTable.Get(i, gb.SkillLevel(i)) is { } sk && gb.GuildLevel >= sk.RequireLevel) ?? 0;
                    GD.Print($"live: guild personal skill {pid} (can use {gb.Me != null && gb.ServerTime() >= gb.Me.Fc8 + 86400}, join {gb.Me?.Fc8}, now {gb.ServerTime()}) use {(pid != 0 && gb.UsePersonalSkill(pid) ? "sent" : "not sent")}");
                    await Frames(60 * 8);
                    var usedSkill = gb.SkillTable?.Get(pid, gb.SkillLevel(pid));
                    GD.Print($"live: guild personal skill {pid} after: effect {usedSkill?.AdditionalEffectId} level {usedSkill?.AdditionalEffectLevel}, mesos {gb.Mesos()}, remain {(usedSkill is { } us ? gb.PersonalSkillRemainSec(us) : -1)} s, own effect {(usedSkill is { } u2 && gb.HasOwnEffect?.Invoke((uint)u2.AdditionalEffectId, (ushort)u2.AdditionalEffectLevel) == true)}");
                    // the page is made once per window: a new window builds the list again with the running skill
                    guildHud.GuildDialog.Close();
                    await Frames(60);
                    guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180);
                    guildHud.GuildDialog.OpenCategoryPage("MemberSkill");
                    await Frames(180);
                    Shot("guild_personal_after.png");
                    await Frames(600);
                    Shot("guild_personal_after2.png");
                    break;
                }
                case "skill":
                {
                    // the Skill page, as it is now (the 24 h lock of the personal skills, a running skill's remaining time)
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 10);
                    guildHud.GuildDialog.OpenCategoryPage("Skill");
                    await Frames(180);
                    Shot("guild_skill_page.png");
                    break;
                }
                case "leave":
                {
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // a field change closes the window
                    await Until(() => guildHud.GuildDialog?.InfoPage != null, 600); await Frames(60);
                    Shot("guild_info_before_leave.png");
                    GD.Print($"live: guild leave button {(guildHud.ClickGuild(guildHud.GuildDialog.InfoPage, "m_leaveGuild") ? "clicked" : "not there")}");
                    await Frames(60);
                    await BoxUp();
                    Shot("guild_leave_box.png");
                    MessageBoxLayer.Instance?.Click(0);
                    await Until(() => !(Instance?.Guilds.InGuild ?? true), 60 * 10);
                    GD.Print($"live: guild leave {((Instance?.Guilds.InGuild ?? true) ? "STILL IN" : "done")}");
                    await Frames(120);
                    Shot("guild_left.png");
                    break;
                }
                case "break":
                {
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // joining a guild replaces the window
                    await Until(() => guildHud.GuildDialog?.InfoPage != null, 600); await Frames(60);
                    Shot("guild_info_before_break.png");
                    GD.Print($"live: guild break button {(guildHud.ClickGuild(guildHud.GuildDialog.InfoPage, "m_breakGuild") ? "clicked" : "not there")}");
                    await Frames(60);
                    await BoxUp();
                    Shot("guild_break_box.png");
                    MessageBoxLayer.Instance?.Click(0);
                    await Until(() => !(Instance?.Guilds.InGuild ?? true), 60 * 10);
                    GD.Print($"live: guild break {((Instance?.Guilds.InGuild ?? true) ? "STILL IN" : "done")}");
                    await Frames(120);
                    Shot("guild_broken.png");
                    break;
                }
                case "mark":
                {
                    // the guild mark upload (UGC kind 6) as the Info page's mark button calls it (OnChangeMark):
                    // MS2_LIVE_GUILD_MARK_IMAGE copied into the mark folder as a player would, the upload dialog's first
                    // thumbnail (the preview on the Info page), Upload, the terms box agreed; then the server's stored path
                    // and the guild's new mark code waited for, with a shot of each step
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }   // joining a guild replaces the window
                    if (guildHud.GuildDialog is not { } markDialog) break;
                    string markImage = TestHooks.Env(Hook.LIVE_GUILD_MARK_IMAGE);
                    if (!string.IsNullOrEmpty(markImage) && System.IO.File.Exists(markImage))
                    {
                        string to = UgcFileService.Global(Ms2.Ui.Hud.UgcManager.FolderOf(Ms2.Ui.Hud.UgcManager.GuildMarkKind) + "\\" + System.IO.Path.GetFileName(markImage));
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
                        System.IO.File.Copy(markImage, to, true);
                    }
                    await Until(() => Instance?.Guilds.InGuild ?? false, 60 * 10);
                    markDialog.OpenCategoryPage("Info");
                    await Frames(120);
                    Shot("guild_mark_before.png");
                    string codeBefore = Instance?.Guilds.Info?.Code ?? "";
                    string stored = null;
                    void Answer(Ms2.Net.Packets.UgcMessage m) { if (m is Ms2.Net.Packets.UgcUploadPath p && p.Kind == Ms2.Ui.Hud.UgcManager.GuildMarkKind) stored = p.Path; }
                    var markLive = Instance;
                    if (markLive != null) markLive.UgcUploadAnswer += Answer;
                    markDialog.OnCallback("OnChangeMark", System.Array.Empty<object>());
                    await Until(() => guildHud.UploadDialog != null, 600); await Frames(120);
                    GD.Print($"live: guild mark dialog {(guildHud.UploadDialog != null ? "open" : "NOT OPEN")}, {guildHud.UploadDialog?.Manager.FileCount} file(s)");
                    Shot("guild_mark_dialog.png");
                    guildHud.ClickUploadDialog("m_imageList", 0.125, 0.125);
                    await Frames(60);
                    Shot("guild_mark_preview.png");
                    guildHud.ClickUploadDialog("m_btnUpload");
                    await Frames(60);
                    Shot("guild_mark_terms.png");
                    MessageBoxLayer.Instance?.Tick(0);
                    await Frames(10);
                    MessageBoxLayer.Instance?.Click(0);
                    await Until(() => stored != null, 60 * 20);
                    GD.Print(stored != null ? $"live: guild mark stored at {stored}" : "live: guild mark: no stored path came back");
                    await Until(() => (Instance?.Guilds.Info?.Code ?? "") != codeBefore, 60 * 10);
                    GD.Print($"live: guild mark code '{codeBefore}' -> '{Instance?.Guilds.Info?.Code}'");
                    if (markLive != null) markLive.UgcUploadAnswer -= Answer;
                    await Frames(180);
                    Shot("guild_mark_after.png");
                    break;
                }
                case "poster":
                case "posterseen":
                {
                    // poster: the guild house poster upload (UGC kind 8). The Info page's house button (onClickEnterHouse),
                    // the house's first poster object walked to, its interact (CInteractGuildPosterObject::vfunc_10,
                    // OpenGuildPosterUpload) with MS2_LIVE_GUILD_MARK_IMAGE copied into the poster folder, the dialog's
                    // first thumbnail, Upload, the terms box agreed; then the stored path, the guild's poster key and the
                    // poster's drawn file waited for. posterseen: a second member waits for a poster change (the guild
                    // packet 0x3a), then enters the house and waits for the poster's downloaded file to be drawn.
                    var posterLive = Instance;
                    if (posterLive == null) break;
                    await Until(() => posterLive.Guilds.InGuild, 60 * 10);
                    LiveInteractObject HousePoster()
                    {
                        var all = posterLive.InteractObjects?.All;
                        for (int i = 0; all != null && i < all.Count; i++)
                            if (all[i].Kind == InteractObjectMessage.KindGuildPoster && all[i].Entity != null) return all[i];
                        return null;
                    }
                    string drawn = null; string drawnOn = null;
                    void Drawn(LiveInteractObject o, string file) { if (!string.IsNullOrEmpty(file)) { drawn = file; drawnOn = o?.Name; } }
                    int changes = 0;
                    void Changed(int id, bool show) { changes++; GD.Print($"live: guild poster {id} changed (show {show})"); }
                    int downloads = 0;
                    void Fetching(string key, string url, string name) => downloads++;
                    posterLive.GuildPosters.PictureChanged += Drawn;
                    posterLive.GuildPosters.DownloadRequested += Fetching;
                    posterLive.Guilds.PosterChanged += Changed;
                    if (step == "posterseen")
                    {
                        await Until(() => changes > 0, 60 * 60 * 20);
                        GD.Print($"live: guild poster changes before the house {changes}");
                        await Frames(120);
                    }
                    if (guildHud.GuildDialog == null) { guildHud.OpenGuildScripted(); await Until(() => guildHud.GuildDialog != null, 600); await Frames(180); }
                    int fieldBefore = posterLive.Portals?.FieldId ?? 0;
                    guildHud.GuildDialog?.OnCallback("onClickEnterHouse", System.Array.Empty<object>());
                    await Until(() => (posterLive.Portals?.FieldId ?? 0) != fieldBefore && HousePoster() != null, 60 * 60);
                    var poster = HousePoster();
                    GD.Print($"live: guild house field {fieldBefore} -> {posterLive.Portals?.FieldId}, poster object {poster?.Name ?? "NONE"}");
                    if (poster == null) { Shot("guild_house_none.png"); posterLive.GuildPosters.PictureChanged -= Drawn; posterLive.GuildPosters.DownloadRequested -= Fetching; posterLive.Guilds.PosterChanged -= Changed; break; }
                    await Frames(180);
                    var at = FieldBuilder.ToGodotPoint(poster.Entity.Position);
                    for (int f = 0; f < 60 * 20 && guildHud.DriveTowardScripted(at, false) > 300; f++) await Frames(1);
                    guildHud.DriveEnd();
                    guildHud.FaceScripted(at);
                    await Frames(60);
                    int posterId = Ms2.Ui.GuildPosterObjects.HousePosterId(poster);
                    Shot($"{step}_house.png");
                    if (step == "poster")
                    {
                        string image = TestHooks.Env(Hook.LIVE_GUILD_MARK_IMAGE);
                        if (!string.IsNullOrEmpty(image) && System.IO.File.Exists(image))
                        {
                            string to = UgcFileService.Global(Ms2.Ui.Hud.UgcManager.FolderOf(Ms2.Ui.Hud.UgcManager.GuildPosterKind) + "\\" + System.IO.Path.GetFileName(image));
                            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
                            System.IO.File.Copy(image, to, true);
                        }
                        string keyBefore = posterLive.Guilds.PosterKey(posterId);
                        string stored = null;
                        void Answer(Ms2.Net.Packets.UgcMessage m) { if (m is Ms2.Net.Packets.UgcUploadPath p && p.Kind == Ms2.Ui.Hud.UgcManager.GuildPosterKind) stored = p.Path; }
                        posterLive.UgcUploadAnswer += Answer;
                        bool can = posterLive.InteractObjects.CanUse(poster);
                        if (can) posterLive.GuildPosterUpload?.Invoke(poster.Name, posterId);     // LiveInteractObjects.cs: the instant interact of a kind 7 object
                        await Until(() => guildHud.UploadDialog != null, 600); await Frames(120);
                        GD.Print($"live: guild poster {posterId} on {poster.Name}: usable {can}, dialog {(guildHud.UploadDialog != null ? "open" : "NOT OPEN")}, {guildHud.UploadDialog?.Manager.FileCount} file(s), key before '{keyBefore}'");
                        Shot("guild_poster_dialog.png");
                        guildHud.ClickUploadDialog("m_imageList", 0.125, 0.125);
                        await Frames(60);
                        Shot("guild_poster_preview.png");
                        guildHud.ClickUploadDialog("m_btnUpload");
                        await Frames(60);
                        Shot("guild_poster_terms.png");
                        MessageBoxLayer.Instance?.Tick(0);
                        await Frames(10);
                        MessageBoxLayer.Instance?.Click(0);
                        await Until(() => stored != null, 60 * 20);
                        GD.Print(stored != null ? $"live: guild poster stored at {stored}" : "live: guild poster: no stored path came back");
                        await Until(() => posterLive.Guilds.PosterKey(posterId) != keyBefore, 60 * 10);
                        GD.Print($"live: guild poster {posterId} key '{keyBefore}' -> '{posterLive.Guilds.PosterKey(posterId)}'");
                        posterLive.UgcUploadAnswer -= Answer;
                    }
                    // the current key's file drawn on this poster (downloaded first when it is not there yet)
                    bool Current() => drawn != null && drawnOn == poster.Name && drawn == Ms2.Ui.GuildPosterObjects.PosterPath(posterLive.Guilds.PosterKey(posterId));
                    await Until(Current, 60 * 30);
                    if (!Current()) posterLive.GuildPosters.UpdatePoster(poster, true);    // the poster as the field's start draws it
                    await Until(Current, 60 * 30);
                    string onDisk = drawn == null ? null : Ms2.Ui.GuildPosterObjects.FileOfPath(drawn);
                    GD.Print($"live: guild poster {posterId} key '{posterLive.Guilds.PosterKey(posterId)}' drawn on {drawnOn ?? "NONE"} from '{drawn}' ({downloads} download(s) asked in this step, file {(onDisk != null && Godot.FileAccess.FileExists(ProfileImageService.PosterDir + onDisk) ? "there" : "MISSING")})");
                    await Frames(120);
                    Shot($"{step}_after.png");
                    posterLive.GuildPosters.PictureChanged -= Drawn;
                    posterLive.GuildPosters.DownloadRequested -= Fetching;
                    posterLive.Guilds.PosterChanged -= Changed;
                    break;
                }
            }
            await tagWatch;
        }
        // MS2_LIVE_BM_SHOTS=<dir> with MS2_LIVE_BM="sell:<item id>:<price>", "buy", "bagreg:<item id or any>" or "meso[:<price>]": the black market opened as its open
        // answer does. sell registers one of that item twice (the register page's OnClickRegister, as the slot and the
        // price box send it, then the boxes' OK) and cancels the second from its row's cancel button; buy searches from the
        // search page's button and buys the first row; bagreg right clicks a tradable bag item with the register page up and logs that the item
        // went into the register slot (mode 11). offer:<item id,item id,...>:<price> registers each of those bag items, each one 10
        // dearer than the last; pages:<category>[:<page>:<row>] picks the category in the two list boxes, searches, turns to the
        // last page and back to <page> and buys its row <row> (0 first);
        // clear[:<n>] takes the own listings back, newest first, down to n (0). A shot after each step as bm_<step>.png.
        string bmShots = TestHooks.Env(Hook.LIVE_BM_SHOTS);
        string bm = TestHooks.Env(Hook.LIVE_BM);
        if (!string.IsNullOrEmpty(bmShots) && !string.IsNullOrEmpty(bm) && tree.CurrentScene is Ui.HudScene bmHud)
        {
            DirAccess.MakeDirRecursiveAbsolute(bmShots);
            void Shot(string name) { flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(bmShots, name)); GD.Print("live: shot " + name); }
            async Task Boxes()
            {
                for (int i = 0; i < 3 && (MessageBoxLayer.Instance?.Shown ?? false); i++)
                {
                    Shot($"bm_box_{System.DateTime.Now:HHmmss}_{i}.png");
                    MessageBoxLayer.Instance.Tick(0);
                    await Frames(20);
                    MessageBoxLayer.Instance.Click(0);
                    await Frames(90);
                }
            }
            for (int i = 0; i < 10 && MessageBoxLayer.Instance?.Shown == true; i++) { MessageBoxLayer.Instance.Click(0); await Frames(30); }
            await Until(() => !bmHud.CutSceneVideoShown, 60 * 150);
            await Frames(240);
            bool bmOpen = bmHud.OpenBlackMarketScripted();
            GD.Print($"live: bm open: {bmOpen} (guide refuses {Ms2.Ui.Guide.GuideManager.RefusesDialogOpen("BlackMarketDialog")}, notice '{bmHud.SystemNoticesScripted.Last}')");
            await Until(() => bmHud.BlackMarketDialog != null, 600); await Frames(180);
            Shot("bm_open.png");
            var book = Instance?.BlackMarket;
            var parts = bm.Split(':');
            if (parts[0] == "sell" && parts.Length == 3 && book != null)
            {
                int itemId = int.Parse(parts[1]); long price = long.Parse(parts[2]);
                GD.Print("live: bm tab register: " + bmHud.ClickBlackMarket("m_buttonBar", "tab:1"));
                await Frames(120);
                for (int n = 0; n < 2; n++)
                {
                    var item = Instance.Items.All.FirstOrDefault(i => i.Id == itemId);
                    if (item == null) { GD.Print("live: bm no item " + itemId); break; }
                    int before = book.OwnProducts.Count;
                    bmHud.BlackMarketDialog?.OnCallback("OnClickRegister", new object[] { item.Uid.ToString(), price.ToString(), 1 });
                    await Frames(30);
                    await Boxes();
                    await Until(() => book.OwnProducts.Count > before, 60 * 8); await Frames(60);
                    GD.Print($"live: bm register {n}: {before} -> {book.OwnProducts.Count} own");
                    Shot($"bm_register_{n}.png");
                }
                int had = book.OwnProducts.Count;
                var cancel = new[] { "find:m_cancelSell" };
                GD.Print("live: bm cancel click: " + bmHud.ClickBlackMarket(cancel));
                await Frames(30);
                await Boxes();
                await Until(() => book.OwnProducts.Count < had, 60 * 8); await Frames(60);
                GD.Print($"live: bm cancel: {had} -> {book.OwnProducts.Count} own");
                Shot("bm_cancel.png");
            }
            else if (parts[0] == "offer" && parts.Length == 3 && book != null)
            {
                long price = long.Parse(parts[2]);
                GD.Print("live: bm tab register: " + bmHud.ClickBlackMarket("m_buttonBar", "tab:1"));
                await Until(() => bmHud.BlackMarketDialog is { IsRegisterPageSelected: true }, 60 * 5); await Frames(60);
                foreach (var id in parts[1].Split(','))
                {
                    int itemId = int.Parse(id);
                    var item = Instance.Items.All.FirstOrDefault(i => i.Id == itemId);
                    if (item == null) { GD.Print("live: bm no item " + itemId); continue; }
                    int before = book.OwnProducts.Count;
                    bmHud.BlackMarketDialog?.OnCallback("OnClickRegister", new object[] { item.Uid.ToString(), price.ToString(), 1 });
                    await Frames(30);
                    await Boxes();
                    await Until(() => book.OwnProducts.Count > before, 60 * 8); await Frames(60);
                    GD.Print($"live: bm offer item {itemId} at {price}: {before} -> {book.OwnProducts.Count} own");
                    price += 10;
                }
                Shot("bm_offer.png");
            }
            else if (parts[0] == "clear" && book != null)
            {
                int keep = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                GD.Print("live: bm tab register: " + bmHud.ClickBlackMarket("m_buttonBar", "tab:1"));
                await Until(() => bmHud.BlackMarketDialog is { IsRegisterPageSelected: true }, 60 * 5); await Frames(120);
                for (int n = 0; n < 28 && book.OwnProducts.Count > keep; n++)
                {
                    int had = book.OwnProducts.Count;
                    bool clicked = bmHud.ClickBlackMarket("find:m_cancelSell");
                    await Frames(30);
                    await Boxes();
                    await Until(() => book.OwnProducts.Count < had, 60 * 8); await Frames(60);
                    GD.Print($"live: bm clear click {clicked}: {had} -> {book.OwnProducts.Count} own");
                    if (book.OwnProducts.Count == had) break;
                }
                Shot("bm_clear.png");
            }
            else if (parts[0] == "pages" && parts.Length is 2 or 4 && book != null && bmHud.BlackMarketDialog is { } market)
            {
                var send = book.Send;
                long bought = 0;
                int asked = 0;
                book.Send = pk =>
                {
                    if (pk is Ms2.Net.Packets.BlackMarketSearchRequest q) { asked++; GD.Print($"live: bm pages search sent: page {q.Condition.Page}"); }
                    if (pk is Ms2.Net.Packets.BlackMarketBuyRequest b) { bought = b.Id; GD.Print($"live: bm pages buy sent: {b.Id} count {b.Count}"); }
                    send(pk);
                };
                try
                {
                    void Row(string step) => GD.Print($"live: bm pages {step}: page {bmHud.BlackMarketTextScripted("m_searchPage", "m_page")} of {book.SearchProducts.Count} results, prev {bmHud.BlackMarketButtonOn("m_searchPage", "m_prevPage")} next {bmHud.BlackMarketButtonOn("m_searchPage", "m_nextPage")}, rows "
                        + string.Join(" ", bmHud.BlackMarketShownScripted().Select(sn => $"{sn}/{book.SearchProducts.FirstOrDefault(e => e.Product.Id == sn)?.Item?.ItemId}/{book.SearchProducts.FirstOrDefault(e => e.Product.Id == sn)?.Product.UnitPrice}")));
                    async Task Pick(string menu, int index)
                    {
                        bool open = bmHud.ClickBlackMarket("m_searchPage", menu);
                        await Frames(40);
                        Shot($"bm_pages_{menu}.png");
                        GD.Print($"live: bm pages {menu} entry {index} \"{bmHud.BlackMarketMenuScripted(menu)[index].Label}\": open {open}, clicked {bmHud.ClickBlackMarketMenuEntry(menu, index)}");
                        await Frames(40);
                    }
                    async Task Search()
                    {
                        await Frames(90);
                        int was = asked;
                        bool clicked = bmHud.ClickBlackMarket("m_searchPage", "find:m_search");
                        await Until(() => asked > was, 60 * 5); await Frames(150);
                        GD.Print($"live: bm pages search click {clicked}, sent {asked - was}");
                    }
                    async Task Turn(string button)
                    {
                        await Frames(90);
                        bmHud.ClickBlackMarket("m_searchPage", button);
                        await Frames(90);
                    }
                    // the main entry whose second list holds the category, then that entry
                    var mains = bmHud.BlackMarketMenuScripted("m_category");
                    // (the second list shows a tab's children, and theirs where a child shows them)
                    Ms2.Ui.BlackMarketTable.Tab Low(IEnumerable<Ms2.Ui.BlackMarketTable.Tab> from) =>
                        from.Select(c => c.Category == parts[1] ? c : c.ShowIncludeLowTab ? Low(c.Children) : null).FirstOrDefault(c => c != null);
                    Ms2.Ui.BlackMarketTable.Tab LowOf(int id) => market.Table.GetTab(id) is { ShowIncludeLowTab: false } t ? Low(t.Children) : null;
                    int main = mains.FindIndex(m => LowOf(m.Id) != null);
                    if (main < 0) GD.Print("live: bm pages FAIL: no second list holds " + parts[1]);
                    else
                    {
                        int want = LowOf(mains[main].Id).Id;
                        await Pick("m_category", main);
                        await Pick("m_lowCategory", bmHud.BlackMarketMenuScripted("m_lowCategory").FindIndex(e => e.Id == want));
                        await Search();
                        Row("first"); Shot("bm_pages_1.png");
                        for (int n = 2; n < 20 && bmHud.BlackMarketButtonOn("m_searchPage", "m_nextPage"); n++) { await Turn("m_nextPage"); Row("next"); Shot($"bm_pages_{n}.png"); }
                        if (parts.Length == 4)
                        {
                            for (int n = 0; n < 20 && bmHud.BlackMarketTextScripted("m_searchPage", "m_page") != parts[2] && bmHud.BlackMarketButtonOn("m_searchPage", "m_prevPage"); n++) await Turn("m_prevPage");
                            Row("buy page");
                            int row = int.Parse(parts[3]);
                            var shown = bmHud.BlackMarketShownScripted();
                            long target = row < shown.Count ? shown[row] : 0;
                            GD.Print($"live: bm pages buy click row {row}: " + bmHud.ClickBlackMarket("m_searchPage", "m_itemList", "row:" + row, "m_buy"));
                            await Frames(30);
                            await Boxes();
                            await Frames(60 * 4);
                            GD.Print($"live: bm pages {(target != 0 && bought == target ? "PASS" : "FAIL")}: row {row} shows {target}, the buy packet asked for {bought}");
                            Row("after the buy"); Shot("bm_pages_bought.png");
                            await Search();
                            Row("new search"); Shot("bm_pages_again.png");
                        }
                    }
                }
                finally { book.Send = send; }
            }
            else if (parts[0] == "bagreg" && parts.Length == 2 && book != null)
            {
                // bagreg:<item id>: the item given when missing, the register page up, the bag opened beside it and the item's slot
                // right clicked (InvenSlot::vfunc_14 case 11): the item lands in the register slot and the reference price is asked for
                bmHud.OpenInventoryScripted();
                int itemId = parts[1] == "any" ? bmHud.RegisterableBagItemScripted() : int.Parse(parts[1]);
                GD.Print($"live: bm bagreg item {itemId}");
                if (itemId == 0) { GD.Print("live: bm bagreg FAIL: the bag holds no item the register takes"); itemId = -1; }
                long Count() { long n = 0; foreach (var e in Instance.Items.All) if (e.Id == itemId) n += e.Amount; return n; }
                if (itemId > 0 && Count() == 0) { bmHud.SubmitChatLine($"/item {itemId}"); await Until(() => Count() > 0, 60 * 8); await Frames(60); }
                GD.Print("live: bm tab register: " + bmHud.ClickBlackMarket("m_buttonBar", "tab:1"));
                await Until(() => bmHud.BlackMarketDialog is { IsRegisterPageSelected: true }, 60 * 5); await Frames(60);
                string textBefore = bmHud.BlackMarketDialog?.RegisterSlotText() ?? "";
                GD.Print($"live: bm bagreg register page {bmHud.BlackMarketDialog?.IsRegisterPageSelected}, slot before \"{textBefore}\"");
                GD.Print("live: bm bagreg bag: " + bmHud.OpenInventoryScripted());
                await Frames(90);
                string slot = bmHud.BagSlotScripted(itemId, Instance.Items.TabOf(itemId));
                Shot("bm_bagreg_before.png");
                bool clicked = bmHud.BagRightClickScripted(slot);
                GD.Print($"live: bm bagreg right click item {itemId} slot {slot}: {clicked}");
                await Until(() => (bmHud.BlackMarketDialog?.RegisterSlotText() ?? "") != textBefore, 60 * 5);
                await Frames(180);
                string text = bmHud.BlackMarketDialog?.RegisterSlotText() ?? "";
                GD.Print($"live: bm bagreg register slot \"{text}\"");
                GD.Print($"live: bm bagreg {(text.Length > 0 && text != textBefore ? "PASS" : "FAIL")}: a bag right click puts the item in the register slot");
                Shot("bm_bagreg_after.png");
            }
            else if (parts[0] == "meso" && Instance?.MesoMarket is { } meso)
            {
                // meso[:<merat price>]: the meso market's pages (the dialog's tabs 2..4). The meso search page's search
                // button and a shot of its rows; the register page with the price typed into m_buyMerat, its register
                // button, the terms box agreed, the new own row; that row's OnClickListItem (the cancel box, agreed); the
                // search page's OnClickListItem of the first row (the buy box, refused); the one-unit page. The movie's row
                // clicks reach the controller as OnClickListItem(marketSN), sent here as the list sends it.
                string price = parts.Length > 1 ? parts[1] : "10";
                async Task Tab(int i)
                {
                    // The movie's meso pages sit behind its Items/Mesos radio: m_radioMeso, then the button bar's
                    // Search/List (/one-unit) button; the movie shows the page and sends onChangeTab itself.
                    bool radio = bmHud.BlackMarketDialog?.CurrentPage < 2 && bmHud.ClickBlackMarket("find:m_radioMeso");
                    if (radio) await Frames(30);
                    bool clicked = bmHud.ClickBlackMarket("m_buttonBar", "tab:" + (i - 2));
                    await Frames(30);
                    bool reached = bmHud.BlackMarketDialog?.CurrentPage == i;
                    if (!reached) bmHud.BlackMarketDialog?.OnCallback("onChangeTab", new object[] { i });
                    GD.Print($"live: bm meso tab {i} {(reached ? "clicked" : "by onChangeTab")} (radio {radio}, bar {clicked})");
                    await Frames(120);
                }
                await Tab(2);
                Shot("bm_meso_search_page.png");
                GD.Print("live: bm meso search click: " + bmHud.ClickBlackMarket("find:m_searchButton"));
                await Frames(60 * 3);
                GD.Print($"live: bm meso search: {meso.MarketProducts.Count} rows");
                Shot("bm_meso_search.png");
                await Tab(3);
                Shot("bm_meso_register_page.png");
                int before = meso.OwnProducts.Count;
                GD.Print("live: bm meso price typed: " + bmHud.SetBlackMarketText(price, "find:m_buyMerat"));
                GD.Print("live: bm meso register click: " + bmHud.ClickBlackMarket("find:m_register"));
                await Frames(30);
                await Boxes();
                await Until(() => meso.OwnProducts.Count > before, 60 * 8); await Frames(60);
                GD.Print($"live: bm meso register: {before} -> {meso.OwnProducts.Count} own");
                Shot("bm_meso_registered.png");
                if (meso.OwnProducts.FirstOrDefault() is { } own)
                {
                    int had = meso.OwnProducts.Count;
                    bmHud.BlackMarketDialog?.OnCallback("OnClickListItem", new object[] { own.Id.ToString() });
                    await Frames(30);
                    await Boxes();
                    await Until(() => meso.OwnProducts.Count < had, 60 * 8); await Frames(60);
                    GD.Print($"live: bm meso cancel: {had} -> {meso.OwnProducts.Count} own");
                    Shot("bm_meso_cancel.png");
                }
                await Tab(2);
                GD.Print("live: bm meso search click: " + bmHud.ClickBlackMarket("find:m_searchButton"));
                await Frames(60 * 3);
                if (meso.MarketProducts.FirstOrDefault() is { } row)
                {
                    bmHud.BlackMarketDialog?.OnCallback("OnClickListItem", new object[] { row.Id.ToString() });
                    await Frames(60);
                    GD.Print($"live: bm meso buy box {(MessageBoxLayer.Instance?.Shown ?? false ? "up" : "not up")} for {row.Id}");
                    Shot("bm_meso_buy_box.png");
                    if (MessageBoxLayer.Instance?.Shown ?? false) { MessageBoxLayer.Instance.Click(1); await Frames(60); }
                }
                await Tab(4);
                Shot("bm_meso_single_page.png");
            }
            else if (parts[0] == "look" && parts.Length == 2 && book != null)
            {
                // look:<item id>: the item's name typed into the search page's name box as key presses (the name candidates
                // under it), the search, the confirm of the found row's buy click (the trade-count text of a trade-limited item,
                // refused), the row's Shift right click (the preview), then the register page's total price number for a
                // bag item put in its slot. A shot after each step as bm_look_<step>.png.
                int itemId = int.Parse(parts[1]);
                string name = bmHud.ItemNameScripted(itemId);
                void Press(Godot.Key key, long unicode, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = unicode, Pressed = down });
                void Shift(bool down) => Input.ParseInputEvent(new InputEventKey
                {
                    Keycode = Godot.Key.Shift, PhysicalKeycode = Godot.Key.Shift, Location = KeyLocation.Left, Pressed = down,
                });
                GD.Print("live: bm look name click: " + bmHud.ClickBlackMarket("m_searchPage", "m_inputName"));
                await Frames(20);
                string typed = name.Length > 2 ? name[..2] : name;
                foreach (char ch in typed) { Press(Godot.Key.None, ch, true); await Frames(2); Press(Godot.Key.None, ch, false); await Frames(4); }
                await Frames(60);
                GD.Print($"live: bm look typed \"{typed}\" of \"{name}\": box text \"{bmHud.BlackMarketTextScripted("m_searchPage", "m_inputName")}\"");
                Shot("bm_look_candidates.png");
                GD.Print("live: bm look full name: " + bmHud.SetBlackMarketText(name, "m_searchPage", "m_inputName"));
                GD.Print("live: bm look search click: " + bmHud.ClickBlackMarket("m_searchPage", "find:m_search"));
                await Until(() => book.SearchProducts.Count > 0, 60 * 8); await Frames(90);
                GD.Print($"live: bm look search: {book.SearchProducts.Count} rows");
                Shot("bm_look_search.png");
                var row = book.SearchProducts.FirstOrDefault(e => e.Item?.ItemId == itemId) ?? book.SearchProducts.FirstOrDefault();
                if (row != null)
                {
                    GD.Print($"live: bm look row {row.Product.Id} item {row.Item?.ItemId} count {row.Product.Count} trade limit {(row.Item != null ? Ms2.Ui.Items.ItemTradeRules.LimitedTradeCount(row.Item)?.ToString() ?? "none" : "none")}");
                    bmHud.BlackMarketDialog?.OnCallback("OnClickBuy", new object[] { row.Product.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "" });
                    await Frames(60);
                    GD.Print($"live: bm look buy box: \"{bmHud.ShownBoxScripted()?.Msg}\"");
                    Shot("bm_look_buybox.png");
                    if (MessageBoxLayer.Instance?.Shown ?? false) { MessageBoxLayer.Instance.Click(1); await Frames(60); }
                    Shift(true);
                    await Frames(10);
                    bmHud.BlackMarketDialog?.GetUserData("OnRightClick", new object[] { "MarketSN", row.Product.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) });
                    await Frames(90);
                    GD.Print($"live: bm look preview: hud {bmHud.ItemPreviewHudOnScripted}, open {bmHud.ItemPreviewOpenScripted} item {bmHud.ItemPreviewItemIdScripted}");
                    Shot("bm_look_preview.png");
#if MS2_TESTHOOKS
                    GD.Print($"live: bm look preview hands: {bmHud.ItemPreviewHandsScripted}");
#endif
                    bmHud.FaceItemPreviewScripted(90f);
                    await Frames(30);
                    Shot("bm_look_preview_back.png");
                    Shift(false);
                    await Frames(30);
                }
                GD.Print("live: bm look tab register: " + bmHud.ClickBlackMarket("m_buttonBar", "tab:1"));
                await Until(() => bmHud.BlackMarketDialog is { IsRegisterPageSelected: true }, 60 * 5); await Frames(60);
                int regId = bmHud.RegisterableBagItemScripted();
                GD.Print("live: bm look bag: " + bmHud.OpenInventoryScripted());
                await Frames(90);
                if (regId > 0)
                {
                    string slot = bmHud.BagSlotScripted(regId, Instance.Items.TabOf(regId));
                    GD.Print($"live: bm look register item {regId}: {bmHud.BagRightClickScripted(slot)}");
                    await Frames(180);
                }
                Shot("bm_look_register_slot.png");
                GD.Print($"live: bm look total price: {bmHud.BlackMarketTotalPriceScripted(12345, 3)}");
                await Frames(30);
                Shot("bm_look_total.png");
            }
            else if (parts[0] == "buy" && book != null)
            {
                GD.Print("live: bm search click: " + bmHud.ClickBlackMarket("m_searchPage", "find:m_search"));
                await Until(() => book.SearchProducts.Count > 0, 60 * 8); await Frames(90);
                GD.Print($"live: bm search: {book.SearchProducts.Count} rows");
                Shot("bm_search.png");
                GD.Print("live: bm buy click: " + bmHud.ClickBlackMarket("m_searchPage", "find:m_buy"));
                await Frames(30);
                await Boxes();
                await Frames(60 * 4);
                Shot("bm_buy.png");
            }
            await Frames(120);
        }

        // MS2_LIVE_CHAT="line|line|...": each line sent from the first chat window, waiting for a chat line to come back (at
        // most 5 s) and 2 s more; "~N" waits N s instead. With MS2_LIVE_CHAT_SHOTS=<dir> the screen is shot after each as
        // chat_<n>.png; "@chatup:N" first scrolls the log N lines up from the bottom. "@warp:<map>", "@skillapply", "@lapenunmount:N", "@statplus:N", "@boxclose",
        // "@statusoptions" and "@optionsclose" press the field limit checks' buttons and open the status options (below).
        // "@preview" is the item "@link" sent, previewed with the itemPreview key held (uimessenger.cpp:4643-4652).
        string chat = TestHooks.Env(Hook.LIVE_CHAT);
        if (!string.IsNullOrEmpty(chat) && tree.CurrentScene is Ui.HudScene chatHud)
        {
            string chatShots = TestHooks.Env(Hook.LIVE_CHAT_SHOTS);
            if (!string.IsNullOrEmpty(chatShots)) DirAccess.MakeDirRecursiveAbsolute(chatShots);
            await Frames(240);
            int n = 0;
            long linkedUid = 0;     // the item "@link" sent, for "@pintip"
            foreach (var line in chat.Split('|'))
            {
                if (line.StartsWith('~') && int.TryParse(line.AsSpan(1), out int wait)) await Frames(60 * wait);   // "~N": wait N s, then shoot
                else if (line.StartsWith("@chatup:") && int.TryParse(line.AsSpan(8), out int up)) { chatHud.ScrollChatUp(up); await Frames(30); }   // "@chatup:N": the first chat window's log N lines up from the bottom
                else if (line == "@return") { chatHud.PressChatReturn(); await Frames(30); }   // "@return": Return in the chat window
                else if (line == "@groupcreate" && Instance != null)
                {
                    // "@groupcreate": the group chat browser's insert button; waits for the new chat (at most 5 s)
                    int before = Instance.GroupChats.ChatCount;
                    chatHud.CreateGroupChat();
                    await Until(() => Instance == null || Instance.GroupChats.ChatCount > before, 60 * 5);
                    GD.Print($"live: group chat create {n}: {Instance?.GroupChats.ChatCount ?? 0} chats (was {before})");
                    await Frames(120);
                }
                else if (line == "@groupinvite") { GD.Print($"live: group invite dialog {n}: {chatHud.OpenGroupInviteDialog()}"); await Frames(60); }   // "@groupinvite": the current group window's invite button
                else if (line.StartsWith("@invite:") && Instance != null)
                {
                    // "@invite:<name>": the name typed into the open invite dialog and Enter; waits for a group chat packet (at most 5 s)
                    int before = Instance.groupChatPackets;
                    GD.Print($"live: group invite {n}: {chatHud.InviteFromGroupDialog(line.Substring(8))}");
                    await Until(() => Instance == null || Instance.groupChatPackets > before, 60 * 5);
                    GD.Print($"live: group invite {n}: {(Instance != null && Instance.groupChatPackets > before ? "a packet came" : "nothing came")}");
                    await Frames(120);
                }
                else if (line.StartsWith("@group:") && Instance != null)
                {
                    // "@group:<text>": the text sent from the current group window; waits for a group chat packet (at most 5 s)
                    int before = Instance.groupChatPackets;
                    GD.Print($"live: group chat line {n}: {(chatHud.SubmitGroupLine(line.Substring(7)) ? "sent" : "not sent")}");
                    await Until(() => Instance == null || Instance.groupChatPackets > before, 60 * 5);
                    GD.Print($"live: group chat line {n}: {(Instance != null && Instance.groupChatPackets > before ? "a packet came" : "nothing came")}");
                    await Frames(120);
                }
                else if (line.StartsWith("@raw:") && Instance != null)
                {
                    // "@raw:<kind>:<text>": a chat line sent as a modified client would, the text as it is (the client's own send
                    // escapes "<" and ">" first); "@groupraw:<text>" the same into the first group chat. Waits 3 s for the line to come back.
                    var parts = line.Substring(5).Split(':', 2);
                    Instance.Send(new Ms2.Net.Packets.UserChatRequest(int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), parts[1], "", 0));
                    GD.Print($"live: raw chat line {n}: kind {parts[0]} sent");
                    await Frames(60 * 3);
                }
                else if (line.StartsWith("@groupraw:") && Instance != null)
                {
                    var rawChat = Instance.GroupChats.Chats.FirstOrDefault();
                    if (rawChat != null) Instance.Send(new Ms2.Net.Packets.GroupChatTalkRequest(line.Substring(10), rawChat.Oid));
                    GD.Print($"live: raw group line {n}: {(rawChat != null ? "sent" : "no group chat")}");
                    await Frames(60 * 3);
                }
                else if (line == "@link")
                {
                    // "@link": the first held item shift-clicked into the chat input from the inventory and sent
                    bool back = false, linked = false;
                    void Seen(Ms2.Net.Packets.ChatMessage m, Func<Ms2.Net.Packets.WeddingChatHall> _) => back = true;
                    void Links(Ms2.Net.Packets.ChatItemLinks l) => linked = true;
                    bool onItem = chatHud.OpenInventoryOnAnItem();
                    if (!onItem) { await Frames(180); onItem = chatHud.OpenInventoryOnAnItem(); }
                    GD.Print($"live: chat link {n}: inventory {(onItem ? "on an item" : "has no item")}");
                    await Frames(120);
                    if (!string.IsNullOrEmpty(chatShots))
                        flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(chatShots, $"chat_{n}_inventory.png"));
                    if (Instance != null) { Instance.UserChat += Seen; Instance.UserChatItemLink += Links; }
                    long uid = chatHud.ShiftClickFirstItemAndSend();
                    linkedUid = uid;
                    GD.Print($"live: chat link {n}: {(uid != 0 ? $"item {uid} linked and sent" : "nothing linked")}");
                    await Until(() => back, 60 * 5);
                    if (Instance != null) { Instance.UserChat -= Seen; Instance.UserChatItemLink -= Links; }
                    GD.Print($"live: chat link {n}: line {(back ? "came back" : "did not come back")}, item links {(linked ? "came" : "did not come")}");
                    await Frames(120);
                }
                else if (line == "@pintip" || line == "@pinachieve")
                {
                    // "@pintip": a left click on the chat link of the item "@link" sent; "@pinachieve": on a trophy link, the
                    // first of the session's trophies with a tooltip (an item link comes back without its item from some
                    // servers). The pinned tooltip, with its close button, opens in the tooltip movie; then a mouse click on
                    // that close button, as input. Shots before (pintip_<n>_open.png) and after (pintip_<n>_closed.png);
                    // logs the shown tooltips each time.
                    var layer = Ui.TooltipLayer.Instance;
                    string pinned;
                    if (line == "@pintip")
                        pinned = linkedUid != 0 ? chatHud.PinChatLinkScripted("getTooltip", linkedUid.ToString(System.Globalization.CultureInfo.InvariantCulture)) : "no item was linked";
                    else
                    {
                        var trophy = Instance?.Achieves.GetList(0, 0, false, false).FirstOrDefault(a => Ui.HudScene.ChatLog.AchieveTooltip(a.Id, Math.Max(1, a.CurGrade)) != null);
                        pinned = trophy == null ? "no trophy with a tooltip"
                            : chatHud.PinChatLinkScripted("getAchieve", trophy.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                Math.Max(1, trophy.CurGrade).ToString(System.Globalization.CultureInfo.InvariantCulture), "", "");
                    }
                    GD.Print($"live: pinned tooltip {n}: {pinned}");
                    await Frames(60);
                    int open = layer?.Controller.Open.Count ?? 0;
                    var at = layer?.CloseButtonPoint();
                    GD.Print($"live: pinned tooltip {n}: {open} tooltip(s) shown, close button {(at is { } a0 ? $"at {a0}" : "not shown")}");
                    if (!string.IsNullOrEmpty(chatShots))
                        flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(chatShots, $"pintip_{n}_open.png"));
                    if (at is { } p0)
                    {
                        var point = flow.GetViewport().GetFinalTransform() * p0;      // the window's pixels
                        Input.ParseInputEvent(new InputEventMouseMotion { Position = point, GlobalPosition = point });
                        await Frames(10);
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = point, GlobalPosition = point });
                        await Frames(2);
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = point, GlobalPosition = point });
                        await Frames(60);
                    }
                    int left = layer?.Controller.Open.Count ?? 0;
                    GD.Print($"live: pinned tooltip {n}: after the close click {left} tooltip(s) shown (was {open}): {(open > left ? "closed" : "not closed")}");
                    if (!string.IsNullOrEmpty(chatShots))
                        flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(chatShots, $"pintip_{n}_closed.png"));
                }
                else if (line.StartsWith("@userdata:"))
                {
                    // "@userdata:<kind>:<arg>:<arg>...": the chat link kind the movie hands to getUserData after a click (moveToHome, billDialog,
                    // searchFromMeratmarket, itemSelect,HongBao): the first chat window answers it as the client does. Shot after 3 s.
                    var ud = line.Substring(10).Split(':');
                    GD.Print($"live: chat link {n}: {chatHud.ChatUserDataScripted(ud[0], ud.Skip(1).ToArray())}");
                    await Frames(60 * 3);
                }
                else if (line == "@preview")
                {
                    // "@preview": the preview of the item "@link" sent, with the itemPreview key held (Shift in the default
                    // key table): UISceneGamePlay::vfunc_15 turns ItemPreviewMgr::IsHudOn on while it is held, and a right
                    // click on the chat link is TooltipManager.showTooltipTextLinkEvent's RIGHT_BUTTON step, the chat movie's
                    // getUserData itemPreview, which opens the linked item (uimessenger.cpp:4643-4652). The link's tooltip is
                    // pinned first (shot preview_<n>_tooltip.png), then the link right-clicked (preview_<n>_open.png).
                    if (linkedUid == 0) GD.Print($"live: chat item preview {n}: nothing was linked");
                    else
                    {
                        void Shift(bool down) => Input.ParseInputEvent(new InputEventKey
                        {
                            Keycode = Godot.Key.Shift, PhysicalKeycode = Godot.Key.Shift, Location = KeyLocation.Left, Pressed = down,
                        });
                        string uid = linkedUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        GD.Print($"live: chat item preview {n}: tooltip {chatHud.PinChatLinkScripted("getTooltip", uid)}");
                        await Frames(60);
                        if (!string.IsNullOrEmpty(chatShots))
                            flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(chatShots, $"preview_{n}_tooltip.png"));
                        Shift(true);
                        await Frames(10);
                        GD.Print($"live: chat item preview {n}: right click at {chatHud.ClickChatItemLink(Godot.MouseButton.Right, true)}");
                        await Frames(2);
                        chatHud.ClickChatItemLink(Godot.MouseButton.Right, false);
                        await Frames(90);
                        GD.Print($"live: chat item preview {n}: hud {chatHud.ItemPreviewHudOnScripted}, open {chatHud.ItemPreviewOpenScripted} item {chatHud.ItemPreviewItemIdScripted}");
                        if (!string.IsNullOrEmpty(chatShots))
                            flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(chatShots, $"preview_{n}_open.png"));
                        Shift(false);
                        await Frames(30);
                        GD.Print($"live: chat item preview {n}: after the key release hud {chatHud.ItemPreviewHudOnScripted}, open {chatHud.ItemPreviewOpenScripted}");
                    }
                }
                else if ((line == "@skillapply" || line.StartsWith("@lapenunmount:")) && tree.CurrentScene is Ui.HudScene lh)
                {
                    // "@skillapply": the skill book (opened first) and its apply button; "@lapenunmount:<slot>": the lapenshard
                    // window (opened first) and its equip page's unmount of that slot. The HUD is the current one (a field move
                    // makes it again). Logs the field's limit content and the box the press showed; the shot keeps the box up.
                    bool skill = line == "@skillapply";
                    bool open = skill ? lh.OpenSkillBookScripted() : lh.OpenLapenshardScripted();
                    await Frames(300);
                    var shown = Ms2.Ui.Hud.MessageBoxQueue.Current();
                    bool pressed = skill ? lh.PressSkillApplyScripted() : int.TryParse(line.AsSpan(14), out int slot) && lh.UnmountLapenshardScripted(slot);
                    await Frames(90);
                    var box = Ms2.Ui.Hud.MessageBoxQueue.Current();
                    GD.Print($"live: {(skill ? "skill apply" : "lapenshard unmount")} {n}: field {Instance?.FieldId}, limitContent 0x{Instance?.CurrentFieldData()?.LimitContent ?? 0:x}, "
                             + $"open {open}, pressed {pressed}, box {(box != null && box != shown ? "\"" + box.Msg + "\"" : "none")}");
                }
                else if (line.StartsWith("@statplus:") && int.TryParse(line.AsSpan(10), out int statRow) && tree.CurrentScene is Ui.HudScene sh)
                {
                    // "@statplus:<row>": the character window (opened first) and the plus button of that stat row (1 to 6); logs the
                    // field's limit content, the box the press showed and the own stat points before and after the server's answer
                    bool open = sh.OpenMyInfoScripted();
                    await Frames(300);
                    int stat = statRow >= 1 && statRow <= Ms2.Net.Packets.StatPointBook.CostIds.Length ? Ms2.Net.Packets.StatPointBook.CostIds[statRow - 1] : -1;
                    var before = sh.StatPointsScripted(stat);
                    var shown = Ms2.Ui.Hud.MessageBoxQueue.Current();
                    bool pressed = sh.PressStatPlusScripted(statRow);
                    await Frames(240);
                    var box = Ms2.Ui.Hud.MessageBoxQueue.Current();
                    var after = sh.StatPointsScripted(stat);
                    GD.Print($"live: stat plus {n}: field {Instance?.FieldId}, limitContent 0x{Instance?.CurrentFieldData()?.LimitContent ?? 0:x}, open {open}, "
                             + $"pressed {pressed}, box {(box != null && box != shown ? "\"" + box.Msg + "\"" : "none")}, stat 0x{stat:x} points "
                             + $"{before.Stat} -> {after.Stat}, remaining {before.Remaining} -> {after.Remaining}, used {before.Used} -> {after.Used}");
                }
                else if (line.StartsWith("@warp:") && tree.CurrentScene is Ui.HudScene wh)
                {
                    // "@warp:<map>": the GM warp line sent from the current HUD's chat window (the first one is gone after a field
                    // move); waits for the field's entry (at most 20 s)
                    int was = Instance?.FieldId ?? 0;
                    GD.Print($"live: warp {n}: /warp {line.Substring(6)} {(wh.SubmitChatLine("/warp " + line.Substring(6)) ? "sent" : "no chat window")}");
                    await Until(() => Instance == null || (Instance.FieldId ?? was) != was, 60 * 20);
                    await Frames(240);
                    GD.Print($"live: warp {n}: field {Instance?.FieldId}");
                }
                else if (line.StartsWith("@standat:") && tree.CurrentScene is Ui.HudScene standHud)
                {
                    // "@standat:<quest>:<right>:<ahead>": the own pc put that far to the right of and beyond the target the quest navigator
                    // traces for the quest, as the camera sees it (GitHub issue #57)
                    var o = line[9..].Split(':');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    bool placed = standHud.StandAtQuestTargetScripted(int.Parse(o[0], inv), float.Parse(o[1], inv), float.Parse(o[2], inv));
                    GD.Print($"live: standat {n}: {(placed ? "placed" : "no navigator target")}");
                    await Frames(90);
                }
                else if (line == "@escape" && tree.CurrentScene is Ui.HudScene escHud) { escHud.Escape(); await Frames(30); }   // "@escape": Esc, which closes the top dialog
                else if (line == "@boxclose")
                {
                    // "@boxclose": the shown message box taken off without an answer
                    if (Ms2.Ui.Hud.MessageBoxQueue.Current() is { } shownBox) Ms2.Ui.Hud.MessageBoxQueue.Remove(shownBox);
                    await Frames(60);
                }
                else if (line == "@statusoptions" && tree.CurrentScene is Ui.HudScene oh)
                {
                    // "@statusoptions": the options dialog on its status page; logs the pet check boxes (null: the movie has no such box)
                    int tab = oh.OpenStatusOptionsScripted();
                    for (int i = 0; i < 600 && !oh.StatusOptionsReadyScripted(); i++) await Frames(1);
                    await Frames(60);
                    GD.Print($"live: status options {n}: tab {tab}, ready {oh.StatusOptionsReadyScripted()}, m_displayHideMyPet "
                             + $"{oh.OptionSelectedScripted("m_displayHideMyPet")?.ToString() ?? "absent"}, m_displayHideOtherPet "
                             + $"{oh.OptionSelectedScripted("m_displayHideOtherPet")?.ToString() ?? "absent"}");
                }
                else if (line == "@optionsclose" && tree.CurrentScene is Ui.HudScene ch) { ch.CloseOptionsScripted(); await Frames(60); }
#if MS2_TESTHOOKS
                else if (await CallChatStep(line, chatHud, n, Frames, Until)) { }   // the recall and air taxi lines (LiveSession.CallRuns.cs)
#endif
                else
                {
                    bool back = false;
                    void Seen(Ms2.Net.Packets.ChatMessage m, Func<Ms2.Net.Packets.WeddingChatHall> _) => back = true;
                    if (Instance != null) Instance.UserChat += Seen;
                    GD.Print($"live: chat line {n}: {(chatHud.SubmitChatLine(line) ? "sent" : "no chat window")}");
                    await Until(() => back, 60 * 5);
                    if (Instance != null) Instance.UserChat -= Seen;
                    await Frames(120);
                }
                if (!string.IsNullOrEmpty(chatShots))
                    flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(chatShots, $"chat_{n}.png"));
                GD.Print($"live: chat state {n}: {chatHud.ChatState()}");
                n++;
            }
        }
        // MS2_LIVE_EMOTE="step|step|...": "dialog" opens the dynamic action dialog; "use:<id>" clicks that emotion in it
        // ("use:first" the first valid learned one with a row, "use:idle" the first with an idleAnim too); "/<word>" types that line in the first chat window ("word:first"
        // the first reserved word of a valid emotion other than the one playing); "sticker"
        // opens the sticker dialog and sends its first usable sticker from the preview; "give:<id>" gives that item with the GM item command, "useitem:<id>" double clicks that bag
        // item and answers its box yes; "preview:<id>" (or "preview:first", "preview:idle") is the dialog's shift + right click
        // on that emotion (the skill preview, a shot each half second for 6 s as preview_<n>_<k>.png); "close" closes both
        // dialogs; "~N" waits N s.
        // The own state and emotion are logged each half second for 6 s after a use; with MS2_LIVE_EMOTE_SHOTS=<dir> a shot after each
        // step as emote_<n>.png.
#if MS2_TESTHOOKS
        await SoundRun(tree, Frames);   // the live sound steps (LiveSession.SoundScript.cs)
#endif
        string emoteRun = TestHooks.Env(Hook.LIVE_EMOTE);
        if (!string.IsNullOrEmpty(emoteRun) && tree.CurrentScene is Ui.HudScene eh)
        {
            string emoteShots = TestHooks.Env(Hook.LIVE_EMOTE_SHOTS);
            if (!string.IsNullOrEmpty(emoteShots)) DirAccess.MakeDirRecursiveAbsolute(emoteShots);
            await Frames(240);
            GD.Print($"live: emote: {Instance?.Emotions.All.Count ?? 0} learned, {Instance?.ChatEmoticons.Groups.Count ?? 0} sticker groups");
            int n = 0;
            foreach (var step in emoteRun.Split('|'))
            {
                if (step.StartsWith('~') && int.TryParse(step.AsSpan(1), out int wait)) await Frames(60 * wait);
                else if (step == "dialog")
                {
                    eh.OpenEmotionDialogScripted();
                    await Frames(180);
                    GD.Print($"live: emote dialog {n}: {eh.EmotionDialogListed} listed");
                }
                else if (step.StartsWith("use:"))
                {
                    uint id = 0;
                    if (step == "use:first") id = eh.FirstValidEmotionScripted(false);
                    else if (step == "use:idle") id = eh.FirstValidEmotionScripted(true);
                    else uint.TryParse(step.AsSpan(4), out id);
                    GD.Print($"live: emote use {n}: {id} {(eh.SelectEmotionScripted(id) ? "clicked" : "dialog closed")}");
                    // the state each half second for 6 s (wall clock: the frame rate of a two-client run is low)
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    string seen = "";
                    for (int half = 1; half <= 12; half++)
                    {
                        while (clock.ElapsedMilliseconds < half * 500) await Frames(1);
                        var (st, em) = eh.OwnEmotionState();
                        seen += $" {half * 0.5:0.0}s:{st:x}/{em}";
                    }
                    GD.Print($"live: emote use {n}: state/emotion{seen}");
                }
                else if (step.StartsWith("preview:"))
                {
                    // "preview:<id>|first|idle": the dialog's onShiftRClick with that emotion (the movie's OnRightClick with
                    // shift held), then a shot each half second for 6 s as preview_<n>_<k>.png
                    uint id = 0;
                    if (step == "preview:first") id = eh.FirstValidEmotionScripted(false);
                    else if (step == "preview:idle") id = eh.FirstValidEmotionScripted(true);
                    else uint.TryParse(step.AsSpan(8), out id);
                    GD.Print($"live: emote preview {n}: {id} {(eh.PreviewEmotionScripted(id) ? "sent" : "dialog closed")}");
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    for (int half = 1; half <= 12; half++)
                    {
                        while (clock.ElapsedMilliseconds < half * 500) await Frames(1);
                        if (!string.IsNullOrEmpty(emoteShots))
                            tree.Root.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"preview_{n}_{half:00}.png"));
                    }
                    GD.Print($"live: emote preview {n}: {eh.SkillPreviewScripted()}");
                }
                else if (step.StartsWith('/') || step == "word:first")
                {
                    string line = step;
                    if (step == "word:first") line = eh.FirstEmotionWordScripted((uint)eh.OwnEmotionState().Emotion) ?? "";
                    GD.Print($"live: emote word {n}: {line} {(line.Length > 0 && eh.SubmitChatLine(line) ? "typed" : "not typed")}");
                    await Frames(60);
                    var (st, em) = eh.OwnEmotionState();
                    GD.Print($"live: emote word {n}: after 1 s state {st:x} emotion {em}");
                }
                else if (step == "sticker" && Instance != null)
                {
                    bool back = false;
                    void Stamp(Ms2.Net.Packets.ChatMessage m, Func<Ms2.Net.Packets.WeddingChatHall> _) => back = true;
                    uint id = eh.OpenStickerDialogScripted();
                    await Frames(180);
                    Instance.UserChat += Stamp;
                    GD.Print($"live: emote sticker {n}: {id} {(id != 0 && eh.SendStickerScripted(id) ? "sent" : "not sent")}");
                    await Until(() => back, 60 * 5);
                    Instance.UserChat -= Stamp;
                    GD.Print($"live: emote sticker {n}: chat line {(back ? "came back" : "did not come back")}");
                    await Frames(60);
                }
                else if (step == "close") { eh.CloseEmoteDialogsScripted(); await Frames(60); }
                else if (step.StartsWith("key:"))
                {
                    // "key:<Godot key name>:<ms>": that key held down for the time (wall clock), then let go
                    var parts = step.Split(':');
                    if (Enum.TryParse<Key>(parts[1], true, out var key) && parts.Length > 2 && int.TryParse(parts[2], out int ms))
                    {
                        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                        var held = System.Diagnostics.Stopwatch.StartNew();
                        while (held.ElapsedMilliseconds < ms) await Frames(1);
                        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                        await Frames(30);
                        GD.Print($"live: key {n}: {key} held {held.ElapsedMilliseconds} ms");
                    }
                }
                else if (step.StartsWith("couple:"))
                {
                    // "couple:<name>[:<emotion id>]": a right press on that player's PC, the popup's couple action item,
                    // then the couple dialog's onSelectEmotion with the emotion (the first valid couple one by default)
                    var parts = step.Split(':');
                    string who = parts[1];
                    await Until(() => Instance != null && Instance.FieldPcs.Any(p => p.Name == who), 60 * 90);
                    System.Collections.Generic.IReadOnlyList<int> items = null;
                    for (int i = 0; i < 20 && (items = eh.RightClickPcScripted(who)) == null; i++) await Frames(30);
                    GD.Print($"live: couple popup {n}: {(items == null ? "no menu" : string.Join(",", items.Select(x => $"0x{x:x}")))}");
                    if (items != null && !string.IsNullOrEmpty(emoteShots))
                    {
                        await Frames(60);
                        flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"emote_{n}_popup.png"));
                    }
                    eh.ClickPopupItemScripted(Ms2.Ui.Hud.PopupMenuController.CoupleAction);
                    await Frames(180);
                    GD.Print($"live: couple dialog {n}: {eh.CoupleDialogListed} listed");
                    if (!string.IsNullOrEmpty(emoteShots))
                        flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"emote_{n}_dialog.png"));
                    uint id = parts.Length > 2 && uint.TryParse(parts[2], out var given) ? given : eh.FirstCoupleEmotionScripted();
                    GD.Print($"live: couple use {n}: {id} {(id != 0 && eh.SelectCoupleEmotionScripted(id) ? "clicked" : "not clicked")}");
                    await Frames(30);
                    GD.Print($"live: couple use {n}: {eh.CoupleStatesScripted(who)}");
                }
                else if (step.StartsWith("coupleanswer"))
                {
                    // "coupleanswer[:no]": the couple invite box (tag coupleEmotion) waited for (at most 300 s), shot and answered
                    var asked = System.Diagnostics.Stopwatch.StartNew();   // wall clock: the asker's own steps come first
                    while (asked.Elapsed.TotalSeconds < 300 && Ms2.Ui.Hud.MessageBoxQueue.Current()?.Extra != "coupleEmotion") await Frames(10);
                    bool boxed = Ms2.Ui.Hud.MessageBoxQueue.Current()?.Extra == "coupleEmotion";
                    GD.Print($"live: couple box {n}: {(boxed ? "shown" : "never shown")}");
                    if (boxed)
                    {
                        await Frames(120);
                        if (!string.IsNullOrEmpty(emoteShots))
                            flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"emote_{n}_box.png"));
                        MessageBoxLayer.Instance?.Click(step.EndsWith(":no") ? 1 : 0);
                        await Frames(30);
                        GD.Print($"live: couple box {n}: {(step.EndsWith(":no") ? "no" : "yes")} clicked, box {(MessageBoxLayer.Instance?.Shown == true ? "still shown" : "closed")}");
                    }
                }
                else if ((step.StartsWith("partyask:") || step == "partyanswer" || step.StartsWith("watchpc:")) && Instance is { } pw)
                    await pw.PartyWatchStep(step, eh, Frames, async (c, max) => await Until(c, max), emoteShots, n);   // LiveSession.PartyWatch.cs
                else if (step == "attack")
                {
                    // "attack": the attack key's skill cast once (the server puts the caster in battle and relays the stance)
                    GD.Print($"live: emote attack {n}: {(eh.AttackScripted() ? "cast" : "no cast")}");
                    await Frames(30);
                }
                else if (step.StartsWith("couplewatch:"))
                {
                    // "couplewatch:<name>:<s>": both couple states each half second, a shot each 2 s
                    var parts = step.Split(':');
                    int secs = parts.Length > 2 && int.TryParse(parts[2], out var w) ? w : 10;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    for (int half = 1; half <= secs * 2; half++)
                    {
                        while (clock.ElapsedMilliseconds < half * 500) await Frames(1);
                        GD.Print($"live: couple watch {n} {half * 0.5:0.0}s: {eh.CoupleStatesScripted(parts[1])}");
                        if (half % 4 == 0 && !string.IsNullOrEmpty(emoteShots))
                            flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"emote_{n}_{half / 2:00}s.png"));
                    }
                }
                else if (step.StartsWith("give:") && int.TryParse(step.AsSpan(5), out int giveId))
                {
                    // "give:<item id>": the GM item command typed into the first chat window, then 2 s for the item to arrive in the bag
                    GD.Print($"live: emote give {giveId}: {(eh.SubmitChatLine($"/item {giveId}") ? "sent" : "no chat window")}");
                    await Frames(120);
                }
                else if (step.StartsWith("useitem:") && int.TryParse(step.AsSpan(8), out int itemId))
                {
                    // "useitem:<item id>": that item double clicked in the bag; a box that comes up is shot and answered yes
                    long uid = 0;
                    for (int i = 0; i < 300 && (uid = eh.UseItemScripted(itemId)) <= 0; i++)
                    {
                        if (i % 30 == 0) GD.Print($"live: emote useitem {n}: try {i}: {eh.UseItemWhy}");
                        await Frames(uid < 0 ? 10 : 60);
                    }
                    GD.Print($"live: emote useitem {n}: {itemId} {(uid > 0 ? $"double clicked ({uid})" : "not in the bag")}: {eh.UseItemWhy}");
                    await Until(() => MessageBoxLayer.Instance?.Shown == true, 60 * 3);
                    bool boxed = MessageBoxLayer.Instance?.Shown == true;
                    GD.Print($"live: emote useitem {n}: box {(boxed ? "shown" : "not shown")}");
                    if (boxed) await Frames(120);                       // the box movie loads before its buttons take a click
                    if (boxed && !string.IsNullOrEmpty(emoteShots))
                        flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"emote_{n}_box.png"));
                    int groups = Instance?.ChatEmoticons.Groups.Count ?? 0, learned = Instance?.Emotions.All.Count ?? 0;
                    if (boxed && Instance?.Inventory is { } bag)
                    {
                        var send = bag.RequestUse;
                        string sent = "no use request";
                        bag.RequestUse = (u, arg) => { sent = $"use request {u} \"{arg}\" sent"; send?.Invoke(u, arg); };
                        MessageBoxLayer.Instance.Click(0);
                        await Frames(30);
                        bag.RequestUse = send;
                        GD.Print($"live: emote useitem {n}: yes clicked, box {(MessageBoxLayer.Instance?.Shown == true ? "still shown" : "closed")}, {sent}");
                    }
                    await Until(() => (Instance?.ChatEmoticons.Groups.Count ?? 0) > groups, 60 * 5);
                    GD.Print($"live: emote useitem {n}: sticker groups {groups} -> {Instance?.ChatEmoticons.Groups.Count ?? 0}, "
                        + $"emotions {learned} -> {Instance?.Emotions.All.Count ?? 0}");
                    await Frames(60);
                }
                if (!string.IsNullOrEmpty(emoteShots))
                {
                    flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(emoteShots, $"emote_{n}.png"));
                    GD.Print($"live: shot emote_{n}.png");
                }
                n++;
            }
        }
        // MS2_LIVE_TRADE: "ask:<name>[:<mesos>[:<item ids>[:<items>]]]" waits for that player in the field and asks through
        // the popup menu's Trade; "answer[:<mesos>[:<item ids>[:<items>]]]" accepts the request box. The items added are the
        // held ones of those ids ("a+b+c", taken in turn; any held item without one; one the inventory may not trade is
        // skipped). Round one: the asker adds two items and takes the first back off, the answerer adds one (with <items>
        // above 0 each side adds that many: a long offer for the summary's line budget); both lock with the mesos and, once the movie's Confirm is on, click it; the trade summary box is answered OK.
        // Round two (after the first trade closed): the asker asks again, adds an item and locks; the answerer then adds one
        // (the server unlocks both) and both lock again, so the asker's summary box warns of the changed offer; the asker
        // cancels the box, then the trade. The bags and mesos are logged before and after each round, the
        // box texts and the buttons under them too; MS2_LIVE_TRADE_SHOTS=<dir> shoots the boxes.
        string tradeRun = TestHooks.Env(Hook.LIVE_TRADE);
        if (!string.IsNullOrEmpty(tradeRun) && tree.CurrentScene is Ui.HudScene th)
        {
            var parts = tradeRun.Split(':');
            bool ask = parts[0] == "ask";
            string mesos = parts.Length > (ask ? 2 : 1) ? parts[ask ? 2 : 1] : "0";
            int[] tradeItems = parts.Length > (ask ? 3 : 2)
                ? parts[ask ? 3 : 2].Split('+').Select(x => int.TryParse(x, out int ti) ? ti : 0).ToArray() : new[] { 0 };
            int tradeItem = tradeItems[0];
            int items = parts.Length > (ask ? 4 : 3) && int.TryParse(parts[ask ? 4 : 3], out int ai) ? ai : 0;
            int TableCount() => th.TradeTableText().Split(", ", System.StringSplitOptions.RemoveEmptyEntries).Length;
            await Frames(240);
            GD.Print($"live: trade: bag before: {th.BagText()}");
            async Task<bool> Open(string who)
            {
                if (ask)
                {
                    Ms2.Net.Packets.UserBlock partner = null;
                    await Until(() => (partner = Instance?.FieldUsers().FirstOrDefault(u => u.Name == who)) != null, 60 * 90);
                    GD.Print(partner != null ? $"live: trade: {who} is in the field" : $"live: trade: {who} never came");
                    if (partner != null) th.TradeAsk(partner.CharacterId);
                }
                else
                {
                    await Until(() => MessageBoxLayer.Instance?.Shown == true, 60 * 120);
                    GD.Print($"live: trade: request box {(MessageBoxLayer.Instance?.Shown == true ? "shown, accepting" : "never shown")}");
                    await Frames(60);
                    MessageBoxLayer.Instance?.Click(0);
                }
                await Until(() => th.TradeDialogShown, 60 * 30);
                GD.Print($"live: trade: dialog {(th.TradeDialogShown ? "open" : "did not open")}");
                await Frames(120);
                return th.TradeDialogShown;
            }
            // the n-th held item, or the next one while an item does not go on the table (a bound or untradable one stays
            // in the bag with its notice)
            async Task Add(int n, int itemId = -1)
            {
                if (itemId < 0) itemId = tradeItem;
                string before = th.TradeTableText();
                for (int k = n; k < n + 16; k++)
                {
                    long uid = th.TradeRightClickItem(k, itemId);
                    await Frames(60);
                    if (uid != 0 && MessageBoxLayer.Instance?.Shown == true) { GD.Print("live: trade: box after the right-click, OK"); MessageBoxLayer.Instance.Click(0); }
                    await Frames(120);
                    GD.Print($"live: trade: table {th.TradeTableText()}");
                    if (uid == 0 || th.TradeTableText() != before) return;
                }
            }
            // a change on either side (the other's mesos among them) unlatches both: lock again while mine is off; the
            // mesos sent last are not sent again (SendTradeMode10), so the relock is the latch alone
            async Task LockBoth()
            {
                th.TradeCallback("OnLock", mesos);
                await Frames(90);
                // by the clock: the two clients seldom run at the same frame rate, and the slow one still lays its things
                for (ulong end = Time.GetTicksMsec() + 120_000; Time.GetTicksMsec() < end && th.TradeDialogShown && !th.TradeBothLatched;)
                {
                    await Until(() => th.TradeBothLatched || !th.TradeMineLatched, 60 * 6);
                    if (!th.TradeMineLatched && th.TradeDialogShown) { GD.Print("live: trade: unlatched, locking again"); th.TradeCallback("OnLock", mesos); await Frames(60); }
                }
                GD.Print($"live: trade: both latched {th.TradeBothLatched}, mine {Instance?.Trades.Confirmed}, table {th.TradeTableText()}");
            }
            string tradeShots = TestHooks.Env(Hook.LIVE_TRADE_SHOTS);
            if (!string.IsNullOrEmpty(tradeShots)) DirAccess.MakeDirRecursiveAbsolute(tradeShots);
            void TradeShot(string name)
            {
                if (string.IsNullOrEmpty(tradeShots)) return;
                th.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(tradeShots, name));
                GD.Print("live: trade: shot " + name);
            }
            static string Plain(string html) => html == null ? "" :
                System.Text.RegularExpressions.Regex.Replace(html.Replace("<br>", " / "), "<[^>]+>", "");
            // the movie's Confirm; its summary box logged and shot, then answered OK (after a Cancel first: the box gone, the
            // dialog still open with both buttons back, nothing confirmed, then the Confirm again)
            async Task ConfirmWithSummary(string tag, bool cancelFirst)
            {
                await Until(() => th.TradeButtonsOn().Confirm, 60 * 30);
                if (!th.TradeClickConfirm()) { GD.Print("live: trade: Confirm never on, not clicked"); return; }
                await Until(() => th.TradeSummaryShown, 60 * 5);
                var box = th.TradeSummaryShown ? th.ShownBoxScripted() : null;
                GD.Print($"live: trade: summary box {(box != null ? "shown" : "not shown")}: {Plain(box?.Msg)}");
                GD.Print($"live: trade: buttons under the box {th.TradeButtonsOn()}, mine {Instance?.Trades.Confirmed}");
                await Frames(30);
                TradeShot($"trade_summary_{tag}.png");
                if (box == null) return;
                if (cancelFirst)
                {
                    th.BagBoxAnswerScripted(box, 1, box.Extra ?? "");
                    await Frames(60);
                    GD.Print($"live: trade: summary cancel: box {(th.TradeSummaryShown ? "still up" : "gone")}, dialog {(th.TradeDialogShown ? "open" : "closed")}, buttons {th.TradeButtonsOn()}, mine {Instance?.Trades.Confirmed}");
                    TradeShot($"trade_summary_{tag}_cancelled.png");
                    return;
                }
                th.BagBoxAnswerScripted(box, 0, box.Extra ?? "");
                GD.Print($"live: trade: summary OK: box {(th.TradeSummaryShown ? "still up" : "gone")}");
            }
            string who = ask && parts.Length > 1 ? parts[1] : "";
            if (await Open(who))
            {
                if (ask)
                {
                    if (items > 0)
                    {
                        for (int i = 0; i < items; i++) await Add(0, tradeItems[i % tradeItems.Length]);   // an added item leaves the bag
                    }
                    else
                    {
                        await Add(0);
                        await Add(0);
                        th.TradeRemoveMine(0);
                        await Frames(120);
                        GD.Print($"live: trade: took slot 0 back, table {th.TradeTableText()}");
                    }
                }
                else if (items > 0) { await Frames(240); for (int i = 0; i < items; i++) await Add(0, tradeItems[i % tradeItems.Length]); await Frames(240); }
                else { await Frames(240); await Add(0); await Frames(240); }   // the asker locks first
                await LockBoth();
                await Frames(60);
                await ConfirmWithSummary(ask ? "asker" : "answerer", cancelFirst: false);
                await Until(() => !th.TradeDialogShown, 60 * 30);
                GD.Print($"live: trade: dialog {(th.TradeDialogShown ? "still open" : "closed")}");
                await Frames(180);
                GD.Print($"live: trade: bag after the trade: {th.BagText()}");
                // round two: the cancel
                if (ask) await Frames(60 * 8);
                if (!th.TradeDialogShown && await Open(who))
                {
                    if (ask)
                    {
                        await Add(0);
                        int mineOnly = TableCount();
                        th.TradeCallback("OnLock", mesos);     // my first lock: the partner offers nothing yet
                        await Frames(90);
                        await Until(() => TableCount() > mineOnly || !th.TradeDialogShown, 60 * 90);
                        GD.Print($"live: trade: the partner's item came, table {th.TradeTableText()}");
                        await Frames(120);
                        await LockBoth();
                        await Frames(60);
                        if (th.TradeBothLatched) await ConfirmWithSummary("changed", cancelFirst: true);
                        await Frames(120);
                        GD.Print("live: trade: cancel");
                        th.TradeCallback("OnCancel");
                    }
                    else
                    {
                        await Until(() => th.TradePartnerLatched, 60 * 30);
                        GD.Print($"live: trade: the asker locked {th.TradePartnerLatched}, adding an item");
                        await Add(0);
                        await LockBoth();
                    }
                    await Until(() => !th.TradeDialogShown, 60 * 30);
                    GD.Print($"live: trade: dialog {(th.TradeDialogShown ? "still open" : "closed")}");
                    await Frames(180);
                    GD.Print($"live: trade: bag after the cancel: {th.BagText()}");
                }
            }
        }
        // MS2_LIVE_MOVES="step|step|...": field moves in game, each waiting for the new field's entry (FieldEntered, at most
        // 90 s) and 3 s more: "warp:<map>" (the GM chat command, the server's RequestFieldEnter), "chat:<line>" (a chat line typed in), "dungeon:<room>" (the GM
        // /dungeon command: the server moves the player to the room's server with GameToGame 0x10), "portal:<id>" or
        // "portal:any" (the player put in that open portal's box, then the action key), "~N" (wait N s), "mark:<name>"
        // (the node count and the managed heap after a full collect). With MS2_LIVE_MOVE_SHOTS=<dir> the screen is shot
        // before and after each move as move_<n>_before.png / move_<n>_after.png. With MS2_LIVE_MOVE_PROBE=1 each move's
        // loading screen gets input: the move key (Up) held and the inventory key (I) pressed under it, and the frames in
        // which any of it reached the player or the HUD are counted (Ms2.Ui.FieldMoveCover); once the cover is down the
        // held key must move the player, which shows the injected key works. "combat:<steps>" (comma separated) and the field steps
        // place:, interact:, reactable:, telescope:, sysshop:, displayimage:, trigger:, learningauto: run the combat grammar's step
        // among the moves (HarnessSteps.RunsAmongMoves), after the field the earlier move entered.
        bool probeInput = TestHooks.Env(Hook.LIVE_MOVE_PROBE) == "1";
        string moves = TestHooks.Env(Hook.LIVE_MOVES);
        if (!string.IsNullOrEmpty(moves) && Instance is { } live)
        {
            string moveShots = TestHooks.Env(Hook.LIVE_MOVE_SHOTS);
            if (!string.IsNullOrEmpty(moveShots)) DirAccess.MakeDirRecursiveAbsolute(moveShots);
            void MoveShot(string name)
            {
                if (string.IsNullOrEmpty(moveShots)) return;
                flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(moveShots, name));
            }
            int entered = 0; long lastMs = 0; int lastMap = 0;
            void Entered(int map, long ms) { entered++; lastMs = ms; lastMap = map; }
            live.FieldEntered += Entered;
            await Frames(240);
            int n = 0;
            foreach (var step in moves.Split('|'))
            {
                if (step.StartsWith('~') && int.TryParse(step.AsSpan(1), out int wait)) { await Frames(60 * wait); continue; }
                if (step.StartsWith("mark:"))
                {
                    await Frames(30);
                    System.GC.Collect(); System.GC.WaitForPendingFinalizers(); System.GC.Collect();
                    GD.Print($"live: mark {step[5..]}: nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)}, objects "
                             + $"{Performance.GetMonitor(Performance.Monitor.ObjectCount)}, managed heap {System.GC.GetTotalMemory(true) / 1024} KiB, "
                             + $"static {Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576:F1} MiB, map {live.CurrentEntry?.MapId}");
                    continue;
                }
                int before = entered, from = live.CurrentEntry?.MapId ?? 0;
                bool sent = false;
                MoveShot($"move_{n}_before.png");
                if (step.StartsWith("warp:"))
                {
                    var parts = step[5..].Split(':');
                    string cmd = "/warp " + parts[0] + (parts.Length > 1 ? " --portal " + parts[1] : "");
                    sent = tree.CurrentScene is Ui.HudScene h && h.SubmitChatLine(cmd);
                    GD.Print($"live: move {n}: {cmd} {(sent ? "sent" : "no chat window")}");
                }
                else if (step.StartsWith("dungeon:"))
                {
                    string cmd = "/dungeon " + step[8..];
                    sent = tree.CurrentScene is Ui.HudScene h && h.SubmitChatLine(cmd);
                    GD.Print($"live: move {n}: {cmd} {(sent ? "sent" : "no chat window")}, {live.Migrations} GameToGame move(s) so far");
                }
                else if (step.StartsWith("roomentry:"))
                {
                    // "roomentry:<room>": the room window's enter request (RoomDungeon 2, UIDungeonRoomInfo::RequestEntry @0x1412b6250), solo
                    // and without portal or ticket: the route a server without the dungeon chat command takes into a lobby
                    live.SendParty(new Ms2.Net.Packets.RoomDungeonEntryRequest(uint.Parse(step[10..]), false, 0, false));
                    GD.Print($"live: move {n}: room entry {step[10..]} sent");
                    sent = true;
                }
                else if (step == "roomfield")
                {
                    // "roomfield": from the room's lobby into its first field (RoomDungeon 9, the type 9 portal's request, PortalAction::SendRoomDungeon), for a server whose
                    // lobby sends no DungeonWaiting; sent by the harness, not by a client window
                    live.SendParty(new Ms2.Net.Packets.RoomDungeonPortalRequest());
                    GD.Print($"live: move {n}: room field entry sent");
                    sent = true;
                }
                else if (HarnessSteps.RunsAmongMoves(step))
                {
                    // the combat grammar's object steps among the moves ("combat:a,b", or place:, interact:, sysshop:, displayimage:, trigger:
                    // and the other field steps alone): the field the last move entered, so interact and the like follow dungeon: or portal:
#if MS2_TESTHOOKS
                    await CombatRun(flow, Frames, async (c, max) => await Until(c, max), HarnessSteps.CombatSteps(step));
#endif
                }
                else if (step.StartsWith("badgedrag:"))
                {
                    // "badgedrag:<x>:<y>": the dungeon revive badge dragged with the left button (pressed at its middle, moved in 12
                    // steps, released) until its top left sits at screen pixel x, y, through the badge's own mouse input
                    var bp = step[10..].Split(':');
                    var to = new Vector2(float.Parse(bp[0], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(bp[1], System.Globalization.CultureInfo.InvariantCulture));
                    if (tree.CurrentScene is Ui.HudScene h && h.FindChild(Ui.HudScene.DungeonReviveTypeName, true, false) is Control badge && badge.IsVisibleInTree())
                    {
                        var r = badge.GetGlobalRect();
                        var grab = r.GetCenter();
                        var end = to + (grab - r.Position);
                        Input.WarpMouse(grab);
                        await Frames(5);
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = grab, GlobalPosition = grab });
                        await Frames(2);
                        for (int i = 1; i <= 12; i++)
                        {
                            var p = grab + (end - grab) * (i / 12f);
                            Input.WarpMouse(p);
                            Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = (end - grab) / 12f });
                            await Frames(2);
                        }
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = end, GlobalPosition = end });
                        await Frames(30);
                        GD.Print($"live: move {n}: badge dragged from {r.Position} to {badge.GetGlobalRect().Position} (asked {to}), stage place {h.DungeonRevivePosition}");
                    }
                    else GD.Print($"live: move {n}: badgedrag: no revive badge shown");
                }
                else if (step.StartsWith("chat:"))
                {
                    // "chat:<line>": a chat line (a GM command) typed in, no field move awaited (a /kill all in a dungeon, say)
                    bool typed = tree.CurrentScene is Ui.HudScene h && h.SubmitChatLine(step[5..]);
                    GD.Print($"live: move {n}: chat {step[5..]} {(typed ? "typed" : "no chat window")}");
                    await Frames(120);
                }
                else if (step.StartsWith("equip:"))
                {
                    // "equip:<itemId>:<slot>": the bag item of that id put on (the equip request, slot 5 the right hand), for a character
                    // whose gear score a dungeon room asks for; the server's equip packet is what dresses it. The combat grammar's
                    // "equip:<id>:<copies>:<item options>" is taken by the branch above (HarnessSteps.RunsAmongMoves)
                    var parts = step[6..].Split(':');
                    int equipId = int.Parse(parts[0]);
                    var worn = live.Items.All.FirstOrDefault(i => i.Id == equipId);
                    if (worn != null) live.SendParty(new Ms2.Net.ItemEquipRequest(worn.Uid, parts.Length > 1 ? byte.Parse(parts[1]) : (byte) 0, 0));
                    GD.Print($"live: move {n}: equip {equipId} {(worn != null ? "sent" : "not in the bag")}");
                    await Frames(120);
                }
                else if (step.StartsWith("hop:") && tree.GetFirstNodeInGroup(FieldContents.Group) is FieldContents hopField && hopField.LivePlayer is { } hop)
                {
                    // "hop:<x>:<y>:<z>:<tx>:<ty>": the pc put at that field point (MS2 axes), then 6 hops of 0.7 s toward (tx, ty) with the
                    // jump key held, 0.4 s at rest. Each frame's pc position (Godot axes, x z y order of the world) goes to
                    // <MS2_LIVE_MOVE_SHOTS>/hop_<n>.tsv as seconds, x, y, z, state: an offline check of a wall sequence, a wall jump from a spot
                    var q = step[4..].Split(':').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    var target = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(q[3], q[4], 0));
                    hop.ScriptDriven = true;
                    hop.EnterIdleOrFall(true);
                    hop.GlobalPosition = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(q[0], q[1], q[2]));
                    hop.ResetMotion();
                    var rows = new System.Text.StringBuilder();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    async Task Hold(double secs, bool toward, bool jump)
                    {
                        double until = clock.Elapsed.TotalSeconds + secs;
                        while (clock.Elapsed.TotalSeconds < until)
                        {
                            var w = (target - hop.GlobalPosition) with { Y = 0 };
                            w = w.LengthSquared() > 1e-6f ? w.Normalized() : Vector3.Zero;
                            // Input2: x right, y forward of the camera (forward = (-sin yaw, 0, -cos yaw))
                            float s = Mathf.Sin(hop.CameraYaw), c = Mathf.Cos(hop.CameraYaw);
                            hop.Input2 = toward ? new Vector2(w.X * c - w.Z * s, w.X * -s + w.Z * -c) : Vector2.Zero;
                            hop.JumpHeld = jump;
                            await Frames(1);
                            var g = hop.GlobalPosition;
                            rows.Append(System.FormattableString.Invariant($"{clock.Elapsed.TotalSeconds:F3}\t{g.X:F2}\t{g.Y:F2}\t{g.Z:F2}\t{hop.State}\n"));
                        }
                    }
                    await Hold(0.5, false, false);
                    for (int k = 0; k < 6; k++) await Hold(0.7, true, true);
                    await Hold(0.4, false, false);
                    hop.Input2 = Vector2.Zero; hop.JumpHeld = false; hop.ScriptDriven = false;
                    if (!string.IsNullOrEmpty(moveShots)) System.IO.File.WriteAllText(System.IO.Path.Combine(moveShots, $"hop_{n}.tsv"), rows.ToString());
                    var end = hop.GlobalPosition;
                    GD.Print($"live: move {n}: hops from ({q[0]}, {q[1]}, {q[2]}) toward ({q[3]}, {q[4]}), ended at godot ({end.X:F1}, {end.Y:F1}, {end.Z:F1}), {rows.ToString().Count(ch => ch == '\n')} frames");
                }
                else if (step.StartsWith("feel:") && tree.GetFirstNodeInGroup(FieldContents.Group) is FieldContents feelField && feelField.LivePlayer is { } feel)
                {
                    // "feel:<x>:<y>:<z>:<tx>:<ty>:<secs>:<jumpMs>:<on>": the movement-feel options in <on> turned on (g stick to stairs
                    // and slopes, c bounce off low ceilings, s smooth stair steps; "-" none) and the rest off, the pc put at that field
                    // point (MS2 axes) and run toward (tx, ty) for secs (in place when the target is the start), the jump key held
                    // from jumpMs for 50 ms and at least one frame (-1 none); then the options as they were. Each frame goes to
                    // <MS2_LIVE_MOVE_SHOTS>/feel_<n>.tsv as seconds, frame ms, the body's x y z (Godot axes), the drawn height
                    // (Player.ShownPosition), grounded, state
                    var a = step[5..].Split(':');
                    var q = a[..7].Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    string optsOn = a.Length > 7 ? a[7] : "-";
                    bool snap0 = Settings.GroundSnap, bump0 = Settings.CeilingBump, smooth0 = Settings.StairSmooth;
                    Settings.GroundSnap = optsOn.Contains('g');
                    Settings.CeilingBump = optsOn.Contains('c');
                    Settings.StairSmooth = optsOn.Contains('s');
                    var target = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(q[3], q[4], 0));
                    bool move = q[3] != q[0] || q[4] != q[1];
                    feel.ScriptDriven = true;
                    feel.Input2 = Vector2.Zero;
                    feel.JumpHeld = false;
                    feel.EnterIdleOrFall(true);
                    feel.GlobalPosition = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(q[0], q[1], q[2]));
                    feel.ResetMotion();
                    await Frames(30);
                    var rows = new System.Text.StringBuilder();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    double last = 0;
                    int pressFrames = 0;
                    while (clock.Elapsed.TotalSeconds < q[5])
                    {
                        double t = clock.Elapsed.TotalSeconds;
                        var w = (target - feel.GlobalPosition) with { Y = 0 };
                        w = move && w.LengthSquared() > 1e-6f ? w.Normalized() : Vector3.Zero;
                        float sy = Mathf.Sin(feel.CameraYaw), cy = Mathf.Cos(feel.CameraYaw);
                        feel.Input2 = new Vector2(w.X * cy - w.Z * sy, w.X * -sy + w.Z * -cy);
                        // held from jumpMs for 50 ms and at least one frame, so a slow frame cannot skip the press
                        feel.JumpHeld = q[6] >= 0 && t * 1000 >= q[6] && (t * 1000 < q[6] + 50 || pressFrames == 0);
                        if (feel.JumpHeld) pressFrames++;
                        await Frames(1);
                        double now = clock.Elapsed.TotalSeconds;
                        var g = feel.GlobalPosition;
                        rows.Append(System.FormattableString.Invariant($"{now:F4}\t{(now - last) * 1000:F2}\t{g.X:F2}\t{g.Y:F2}\t{g.Z:F2}\t{feel.ShownPosition.Y:F2}\t{(feel.Grounded ? 1 : 0)}\t{feel.State}\n"));
                        last = now;
                    }
                    feel.Input2 = Vector2.Zero; feel.JumpHeld = false; feel.ScriptDriven = false;
                    (Settings.GroundSnap, Settings.CeilingBump, Settings.StairSmooth) = (snap0, bump0, smooth0);
                    if (!string.IsNullOrEmpty(moveShots)) System.IO.File.WriteAllText(System.IO.Path.Combine(moveShots, $"feel_{n}.tsv"), rows.ToString());
                    GD.Print($"live: move {n}: feel {step[5..]}: {rows.ToString().Count(ch => ch == '\n')} frames, ended at godot ({feel.GlobalPosition.X:F1}, {feel.GlobalPosition.Y:F1}, {feel.GlobalPosition.Z:F1})");
                }
                else if (step.StartsWith("room:") && tree.CurrentScene is Ui.HudScene rh)
                {
                    // "room:<room>": the dungeon room window opened on that room through the party link, left open (a level change
                    // through a chat step, then the enter state packet, shows in its limit lines)
                    rh.PartyLinkClick("dungeonRoom," + step[5..]);
                    await Frames(120);
                    MoveShot($"move_{n}_room.png");
                    GD.Print($"live: move {n}: room {step[5..]} window {rh.DungeonRoomText()}");
                }
                else if (step == "dsearch" && tree.CurrentScene is Ui.HudScene dh)
                {
                    // "dsearch": the search dialog (0x4f1c) opened through its HUD route, its state logged and a shot, then left open
                    sent = dh.DungeonSearchScripted();
                    await Frames(90);
                    MoveShot($"move_{n}_dsearch.png");
                    GD.Print($"live: move {n}: dsearch {dh.DungeonSearchText()}");
                }
                else if (step == "dselect" && tree.CurrentScene is Ui.HudScene sh)
                {
                    // "dselect": the search dialog's setting button on page 1 (normal), so the room picker (0x4f22) opens; a shot of it
                    sent = sh.DungeonSearchSelectScripted(1);
                    await Frames(90);
                    MoveShot($"move_{n}_dselect.png");
                    GD.Print($"live: move {n}: dselect {sh.DungeonSearchSelectText()}");
                }
                else if (step == "finder" && tree.CurrentScene is Ui.HudScene fh)
                {
                    // "finder": the dungeon finder opened through its HUD route, its state logged and a shot of it, then left open
                    sent = fh.DungeonControlCenterScripted();
                    await Frames(90);
                    MoveShot($"move_{n}_finder.png");
                    GD.Print($"live: move {n}: finder {fh.DungeonControlCenterText()}");
                }
                else if ((step.StartsWith("portal:") || step.StartsWith("gated:") || step.StartsWith("touch:")) && tree.GetFirstNodeInGroup(FieldContents.Group) is FieldContents fc)
                {
                    // portal:<id|any> walks into a server-listed portal the action key goes to; gated:<id|any> into one it
                    // must not (hidden, without glow, or of a type whose path is not ported): the key there sends nothing;
                    // touch:<id|any> stands in the box and presses no key, so only a touch portal (action kind 1) sends
                    bool gated = step.StartsWith("gated:"), touchOnly = step.StartsWith("touch:");
                    string id = step[(step.IndexOf(':') + 1)..];
                    var list = live.Portals?.All ?? (IReadOnlyList<Ms2.Ui.LivePortal>)Array.Empty<Ms2.Ui.LivePortal>();
                    bool Open(Ms2.Ui.LivePortal x) => x.Glow && x.TargetMap != 0 && x.Type is not (8 or 9 or 0xc or 0xe or 0x10 or 0x11);
                    var p = id == "any" ? list.FirstOrDefault(x => x.HasBox && (gated ? !Open(x) : Open(x))) : list.FirstOrDefault(x => x.Id.ToString() == id);
                    int sends = live.PortalSends;
                    if (p != null && fc.StandInPortal(p.Id))
                    {
                        await Frames(60);   // the position goes out with the next sync, as a walk into the box would; the poll runs each frame
                        MoveShot($"move_{n}_in_portal.png");
                        if (!touchOnly && fc.LivePortalPoll()) fc.LivePortalUse();
                        await Frames(10);
                        sent = live.PortalSends > sends;
                    }
                    string what = p == null ? "not listed here" : $"{p.Id} type {p.Type} shown {p.Shown} glow {p.Glow} -> field {p.TargetMap}";
                    if (gated)
                    {
                        GD.Print($"live: move {n}: gated portal {id} ({what}): {(p == null ? "SKIP" : sent ? "FAIL, a move was sent" : "OK, nothing sent")}");
                        sent = false;
                    }
                    else GD.Print($"live: move {n}: {(touchOnly ? "touch, no key: portal" : "portal")} {id} ({what}), {(sent ? "sent" : "not sent")}");
                }
                var probe = sent && probeInput ? ProbeUnderCover(n) : null;
                if (sent)
                {
                    await Until(() => entered > before, 60 * 90);
                    if (probe != null) await probe;
                    // the longest frame in the 3 s after the entry: a hitch once the new field is up
                    var clock = System.Diagnostics.Stopwatch.StartNew(); double worst = 0;
                    for (int i = 0; i < 180; i++) { double t0 = clock.Elapsed.TotalMilliseconds; await Frames(1); worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds - t0); }
                    GD.Print(entered > before ? $"live: move {n}: map {from} -> {lastMap} in {lastMs} ms, longest frame after {worst:F0} ms"
                                              : $"live: move {n}: no field entry from map {from}");
                }
                MoveShot($"move_{n}_after.png");
                n++;
            }
            live.FieldEntered -= Entered;
        }
        // MS2_LIVE_PARTY: "ask:<name>" or "answer", on two clients in one field (MS2_LIVE_MOVES warps both first); shots in
        // MS2_LIVE_PARTY_SHOTS. Round one: the asker clicks the chat link "inviteParty,<name>", the answerer accepts the invite
        // box; both windows open; the asker starts a ready check and both answer its box; the asker hands over the lead; the new
        // leader kicks the asker. Round two: the asker invites again, the answerer accepts, the asker leaves. The party book
        // (members, leader) is logged at each step on both sides.
        string partyRun = TestHooks.Env(Hook.LIVE_PARTY);
        if (!string.IsNullOrEmpty(partyRun) && Instance is { } pl && tree.CurrentScene is Ui.HudScene ph)
        {
            var pp = partyRun.Split(':');
            bool typedChat = pp[0] is "askchat" or "answerchat";               // the party chat run: typed party lines in both directions
            bool frames = pp[0] is "askframes" or "answerframes";       // the member frames run: levels, deaths and a quit seen in the window
            bool voteRun = pp[0] is "askvote" or "answervote";                   // the vote kick run: four clients
            bool searchRun = pp[0] is "asksearch" or "answersearch";            // the party search run: two clients
            bool joinLink = pp[0] == "joinlink";                                 // the dungeon join links run: one client
            bool dpsRun = pp[0] is "askdps" or "answerdps";                     // the party damage meter run: two clients
            bool clubRun = pp[0] is "askclub" or "answerclub";                  // the club run: two clients, the asker creates a club from the party
            bool dungeonRun = pp[0] == "dungeonroom";                            // the dungeon room window run: one client
            bool socialRun = pp[0] is "asksocial" or "answersocial";            // the group chat invite and party recall run: two clients
            bool asker = pp[0] is "ask" or "askframes" or "askchat" or "askvote" or "asksearch" or "askdps" or "askgiveup" or "askclub" or "asksocial";
            string partner = asker && pp.Length > 1 ? pp[1] : "";
            string role = asker ? "A" : "B";
            string partyShots = TestHooks.Env(Hook.LIVE_PARTY_SHOTS);
            if (!string.IsNullOrEmpty(partyShots)) DirAccess.MakeDirRecursiveAbsolute(partyShots);
            void PShot(string name)
            {
                GD.Print($"live: party {role}: {name}: {ph.PartyText()}");
                if (!string.IsNullOrEmpty(partyShots))
                    flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(partyShots, $"{role}_{name}.png"));
            }
            async Task<bool> Box(string what, int seconds)
            {
                await Until(() => MessageBoxLayer.Instance?.Shown == true, 60 * seconds);
                bool shown = MessageBoxLayer.Instance?.Shown == true;
                GD.Print($"live: party {role}: {what} box {(shown ? "shown" : "never shown")}");
                if (!shown) return false;
                await Frames(60);
                PShot(what + "_box");
                MessageBoxLayer.Instance?.Click(0);
                await Frames(60);
                return true;
            }
            async Task<bool> Joined(bool joined, int seconds)
            {
                await Until(() => pl.Party.IsInParty == joined && (!joined || pl.Party.Members.Count > 1), 60 * seconds);
                await Frames(120);
                return pl.Party.IsInParty == joined;
            }
            long Other() => pl.Party.Members.FirstOrDefault(m => m.CharacterId != pl.CharacterId)?.CharacterId ?? 0;
            await Frames(240);
            // a new character's opening cut scene movie covers the field: the HUD's Esc skips it, as in the movie scene's own run
            var movieClock = System.Diagnostics.Stopwatch.StartNew();   // a slow run (two clients) must not wait 20 s of frames for a cut scene that never plays
            await Until(() => pl.Movie.IsPlaying || movieClock.Elapsed.TotalSeconds > 25, 60 * 20);
            if (pl.Movie.IsPlaying)
            {
                ph.Escape();
                await Frames(60);
                if (MessageBoxLayer.Instance?.Shown == true) MessageBoxLayer.Instance.Click(0);   // the movie's Esc asks first (box 0x88c): yes
                GD.Print($"live: party {role}: opening movie {pl.Movie.CutSceneId} skipped");
                await Until(() => !pl.Movie.IsPlaying, 60 * 15);
                await Frames(120);
            }
            if (searchRun)
            {
                // MS2_LIVE_PARTY "asksearch" / "answersearch": A (alone) opens the search window, registers a listing, opens the register
                // window on it (view and remove only) and removes the listing while B's list still shows it (B's join then gets the server's
                // error and a refresh); then A lists again and B joins through the list. B opens the search window, refreshes until the
                // listing shows, whispers and right clicks its chief. Each step is logged with the party book and shot.
                const string title1 = "Search listing one", title2 = "Search listing two";
                await Until(() => ph.PartySearchOpenScripted(), 60 * 10);
                await Frames(60 * 2);
                PShot("opened");
                if (asker)
                {
                    // round one: the listing is removed while B's list still shows it (B's join then gets the server's error)
                    GD.Print($"live: party A: register: {ph.PartySearchRegisterScripted(title1, true, false)}");
                    await Frames(60 * 3);
                    PShot("register_sent");
                    await Until(() => !pl.Party.Recruitment.IsEmpty, 60 * 30);
                    await Frames(60 * 2);
                    GD.Print($"live: party A: listing {pl.Party.Recruitment.Title} party {pl.Party.IsInParty}");
                    PShot("listed");
                    await Frames(60 * 40);
                    GD.Print($"live: party A: modify window: {ph.PartySearchRegisterScripted("", false, true)}: {ph.PartySearchRegisterText()}");
                    await Frames(60 * 3);
                    PShot("modify_window");
                    GD.Print($"live: party A: remove: {ph.PartySearchRemoveScripted()}");
                    await Frames(60);
                    PShot("remove_box");
                    MessageBoxLayer.Instance?.Click(0);
                    await Until(() => pl.Party.Recruitment.IsEmpty, 60 * 20);
                    await Frames(60 * 3);
                    PShot("removed");
                    GD.Print($"live: party A: listing {(pl.Party.Recruitment.IsEmpty ? "gone" : pl.Party.Recruitment.Title)}");
                    // round two: a new listing, B joins through the list
                    await Frames(60 * 30);
                    GD.Print($"live: party A: register again: {ph.PartySearchRegisterScripted(title2, true, false)}");
                    await Until(() => !pl.Party.Recruitment.IsEmpty, 60 * 30);
                    await Frames(60 * 2);
                    PShot("listed_again");
                    await Until(() => pl.Party.IsInParty && pl.Party.Members.Count > 1, 60 * 240);
                    await Frames(60 * 3);
                    PShot("joined");
                    await Frames(60 * 10);
                    PShot("after");
                }
                else
                {
                    async Task<bool> Seen(string title)
                    {
                        bool seen = false;
                        for (int i = 0; i < 80 && !seen; i++)
                        {
                            ph.PartySearchRefreshScripted();
                            await Frames(60 * 3);
                            seen = pl.Party.Results.Any(r => r.Title == title);
                        }
                        return seen;
                    }
                    GD.Print($"live: party B: listing seen {await Seen(title1)}");
                    PShot("list");
                    GD.Print($"live: party B: whisper {ph.PartySearchRowScripted(title1, "whisper")}");
                    await Frames(60 * 2);
                    PShot("whisper");
                    GD.Print($"live: party B: open after the whisper {ph.PartySearchOpenScripted()}");    // a phone's page made room for the chat
                    await Seen(title1);
                    GD.Print($"live: party B: chief menu {ph.PartySearchRowScripted(title1, "chief")}");
                    await Frames(60 * 2);
                    PShot("chief_menu");
                    await Frames(60 * 45);
                    // the listing is gone on the server, the row still shows: the join is answered with a party result message
                    PShot("stale_list");
                    GD.Print($"live: party B: stale join {ph.PartySearchRowScripted(title1, "join")}");
                    await Frames(60 * 5);
                    PShot("stale_join");
                    GD.Print($"live: party B: after the stale join: {ph.PartySearchText()}");
                    GD.Print($"live: party B: listing two seen {await Seen(title2)}");
                    PShot("list_two");
                    GD.Print($"live: party B: join {ph.PartySearchRowScripted(title2, "join")}");
                    await Frames(60 * 4);
                    PShot("join_sent");
                    await Box("join", 5);
                    bool joined = await Joined(true, 40);
                    GD.Print($"live: party B: joined {joined}, window {ph.PartyWindowShown}");
                    PShot("party");
                    await Frames(60 * 10);
                    PShot("after");
                }
            }
            else if (clubRun)
            {
                // MS2_LIVE_PARTY "askclub:<name>:<club name>" / "answerclub": the invite and the join as in the first round, then the asker sends
                // the create request (the party window's), the leader's book answers the staged club, the other client answers its box, and
                // both books are logged with the club and its members.
                bool joined = false;
                await Until(() => asker ? pl.FieldUsers().Any(u => u.Name == partner) : MessageBoxLayer.Instance?.Shown == true, 60 * 120);
                for (int attempt = 0; attempt < 4 && !joined; attempt++)   // a notice box can stand before the invite's: ask and answer again
                {
                    if (asker) { await Frames(120); ph.PartyLinkClick("inviteParty," + partner); }
                    else if (attempt > 0) await Box("invite again", 40);
                    else await Box("invite", 120);
                    joined = await Joined(true, 40);
                }
                GD.Print($"live: party {role}: joined {joined}");
                await Frames(60 * 3);
                string BookText() => $"clubs {pl.Clubs.ClubCount} invites {pl.Clubs.InviteCount} " + string.Join("; ", pl.Clubs.Clubs.Select(c =>
                    $"club {c.Id} '{c.Name}' state {c.State} leader '{c.LeaderName}' members [{string.Join(",", c.Members.Select(m => m.Info.Name + (m.IsOnline ? "+" : "-")))}]"));
                if (asker)
                {
                    GD.Print($"live: party {role}: book before: {BookText()}");
                    foreach (var left in pl.Clubs.Clubs.ToList())       // a club from an earlier run stands in the way of a new one: withdraw from it first
                    {
                        GD.Print($"live: party {role}: withdraw from club {left.Id}: {pl.Clubs.Withdraw(left.Id)}");
                        await Until(() => pl.Clubs.ClubCount == 0, 60 * 20);
                    }
                    GD.Print($"live: party {role}: book clean: {BookText()}");
                    pl.SendParty(new Ms2.Net.Packets.ClubCreateRequest(pp.Length > 2 ? pp[2] : "Club"));
                }
                else if (await Box("club", 60)) GD.Print($"live: party {role}: club box answered");
                await Until(() => pl.Clubs.Clubs.Any(c => c.State == 2), 60 * 60);
                await Frames(120);
                GD.Print($"live: party {role}: book after: {BookText()}");
                PShot("club");
                await Frames(60 * 10);
            }
            else if (socialRun)
            {
                // MS2_LIVE_PARTY "asksocial:<name>" / "answersocial": after the invite and the join the asker opens the popup menu on
                // the answerer's PC and picks Invite to Group Chat (0x1f6) twice: with no chat it creates one with the name, with one
                // it shows the groupList box. Then the asker's party recall without a party_call scroll: box 0xc64 (buy_scroll), its
                // yes casts the recall (Party 0x1d) and the answerer gets the recall box, whose yes takes it to the asker's field.
                if (asker)
                {
                    await Until(() => pl.FieldUsers().Any(u => u.Name == partner), 60 * 120);
                    await Frames(120);
                    ph.PartyLinkClick("inviteParty," + partner);
                }
                else await Box("invite", 120);
                bool joined = await Joined(true, 60);
                GD.Print($"live: party {role}: joined {joined}");
                await Frames(60 * 3);
                if (asker)
                {
                    for (int round = 1; round <= 2; round++)
                    {
                        int before = pl.GroupChats.ChatCount;
                        var items = ph.RightClickPcScripted(partner);
                        string via = "field";
                        if (items == null || !items.Contains(Ms2.Ui.Hud.PopupMenuController.InviteToGroupChat))
                        {
                            // both stand on the spawn point, so the field click can land on the own body (the own menu);
                            // the community window's nearby tab opens the same flags (0x3f3fe) for the partner
                            long partnerId = pl.FieldUsers().FirstOrDefault(u => u.Name == partner)?.CharacterId ?? 0;
                            items = ph.NearbyMenuScripted(partnerId);
                            via = "nearby";
                        }
                        GD.Print($"live: party A: group round {round}: {via} popup items {(items == null ? "none" : string.Join(",", items.Select(i => "0x" + i.ToString("x"))))}");
                        if (items == null || !items.Contains(Ms2.Ui.Hud.PopupMenuController.InviteToGroupChat)) break;
                        ph.ClickPopupItemScripted(Ms2.Ui.Hud.PopupMenuController.InviteToGroupChat);
                        await Frames(60 * 2);
                        if (MessageBoxLayer.Instance?.Shown == true)
                        {
                            PShot($"group{round}_box");
                            GD.Print($"live: party A: group round {round}: box shown ({pl.GroupChats.ChatCount} chats)");
                            MessageBoxLayer.Instance.Click(1);
                            await Frames(60);
                        }
                        else
                        {
                            await Until(() => pl.GroupChats.ChatCount > before, 60 * 10);
                            GD.Print($"live: party A: group round {round}: chats {before} -> {pl.GroupChats.ChatCount}");
                            PShot($"group{round}_created");
                        }
                        await Frames(60 * 2);
                    }
                    await Frames(60 * 25);                               // the answerer warps to another field first
                    GD.Print($"live: party A: recall: merets {pl.Me.MeratBalance}, field {pl.FieldId}");
                    pl.RecallFromPartyWindow();
                    bool shown = await Box("recall_buy_scroll", 10);
                    await Frames(60 * 12);                               // the recall cast, then the send
                    GD.Print($"live: party A: recall: box {shown}, merets after {pl.Me.MeratBalance}");
                    PShot("recall_after");
                }
                else
                {
                    await Frames(60 * 8);
                    if (MessageBoxLayer.Instance?.Shown == true) { PShot("group_box"); MessageBoxLayer.Instance.Click(0); await Frames(60 * 2); }
                    GD.Print($"live: party B: group chats {pl.GroupChats.ChatCount}");
                    PShot("group_after");
                    int home = pl.FieldId ?? 0;
                    GD.Print($"live: party B: warp away: {ph.SubmitChatLine("/warp 2000062")}");
                    await Until(() => (pl.FieldId ?? 0) != home, 60 * 15);
                    await Frames(60 * 3);
                    int field = pl.FieldId ?? 0;
                    // the offer is a notice of UIRecallScrollNotifyDialog (RecallScroll 0xBC); its click shows the yes / no box 0xb62
                    await Until(() => ph.RecallNoticeSlot() >= 0, 60 * 90);
                    int slot = ph.RecallNoticeSlot();
                    GD.Print($"live: party B: recall notice slot {slot}");
                    if (slot >= 0) PShot("recall_notice");
                    bool offered = slot >= 0 && ph.ClickRecallNotice(slot) && await Box("recall_offer", 10);
                    await Until(() => (pl.FieldId ?? 0) != field, 60 * 30);
                    await Frames(60 * 4);
                    GD.Print($"live: party B: recall: offer {offered}, field {field} -> {pl.FieldId}");
                    PShot("recall_arrived");
                }
            }
            else if (dpsRun)
            {
                // MS2_LIVE_PARTY "askdps:<name>" / "answerdps": after the invite and the join both clients open the party damage meter
                // (Ctrl+Q's toggle), each spawns a mob (MS2_LIVE_COMBAT_MOB) and attacks it until it dies (the combat run's attack step);
                // the ranking, the group's timer and each mode of the meter are logged and shot while the other's hits arrive.
                if (asker)
                {
                    UserBlock who = null;
                    await Until(() => (who = pl.FieldUsers().FirstOrDefault(u => u.Name == partner)) != null, 60 * 120);
                    await Frames(120);
                    ph.PartyLinkClick("inviteParty," + partner);
                }
                else await Box("invite", 120);
                bool joined = await Joined(true, 60);
                GD.Print($"live: party {role}: joined {joined}");
                await Frames(60 * 3);
                async Task PressKeyOf(Godot.Key key, bool ctrl, KeyLocation where = KeyLocation.Unspecified)
                {
                    foreach (bool down in new[] { true, false })
                    {
                        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down, CtrlPressed = ctrl && down, Location = where });
                        await Frames(4);
                    }
                }
                // Ctrl+Q as the keyboard gives it: the left Ctrl down, Q down and up under it, the Ctrl up
                Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Ctrl, PhysicalKeycode = Godot.Key.Ctrl, Pressed = true, CtrlPressed = true, Location = KeyLocation.Left });
                await Frames(4);
                await PressKeyOf(Godot.Key.Q, true);
                Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Ctrl, PhysicalKeycode = Godot.Key.Ctrl, Pressed = false, Location = KeyLocation.Left });
                await Frames(60);
                GD.Print($"live: party {role}: Ctrl+Q opened the meter: {ph.PartyDpsText().StartsWith("open True")}");
                if (!ph.PartyDpsText().StartsWith("open True")) GD.Print($"live: party {role}: dps toggle (scripted): {ph.PartyDpsToggleScripted()}");
                await Frames(60 * 3);
                GD.Print($"live: party {role}: dps before: {ph.PartyDpsText()}");
                PShot("dps_open");
#if MS2_TESTHOOKS
                System.Environment.SetEnvironmentVariable(Hook.LIVE_COMBAT_STEP, "attack");
                System.Environment.SetEnvironmentVariable(Hook.LIVE_COMBAT_SHOTS, System.IO.Path.Combine(partyShots ?? ".", "combat" + role));
                await CombatRun(flow, Frames, async (c, max) => await Until(c, max));
#endif
                await Frames(60 * 4);
                GD.Print($"live: party {role}: dps after the attack: {ph.PartyDpsText()}");
                PShot("dps_after");
                for (int mode = 1; mode <= 7; mode++)
                {
                    GD.Print($"live: party {role}: next mode {ph.PartyDpsNextModeScripted()}");
                    await Frames(60 * 2);
                    GD.Print($"live: party {role}: dps mode {mode % 7}: {ph.PartyDpsText()}");
                    PShot("dps_mode" + (mode % 7));
                }
                await Frames(60 * 20);                                   // the other client's attacks arrive meanwhile
                GD.Print($"live: party {role}: dps at the end: {ph.PartyDpsText()}");
                PShot("dps_end");
                await PressKeyOf(Godot.Key.Escape, false);
                await Frames(60 * 2);
                GD.Print($"live: party {role}: Esc closed the meter: {!ph.PartyDpsText().StartsWith("open True")}");
                PShot("dps_closed");
            }
            else if (typedChat)
            {
                // MS2_LIVE_PARTY "askchat:<name>" / "answerchat": after the invite and the join the asker selects the party target with
                // the party command and types a line, the answerer answers with one; the asker then leaves and types again: no party,
                // so the client sends nothing and shows notice 0x335 (SendChat's party case).
                string partyCmd = TestHooks.Env(Hook.LIVE_PARTY_CMD) ?? "/p";
                if (asker)
                {
                    UserBlock who = null;
                    await Until(() => (who = pl.FieldUsers().FirstOrDefault(u => u.Name == partner)) != null, 60 * 120);
                    await Frames(120);
                    ph.PartyLinkClick("inviteParty," + partner);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party A: in party {joined}");
                    await Frames(60 * 3);
                    GD.Print($"live: party A: select {partyCmd}: {ph.SubmitChatLine(partyCmd)}");
                    await Frames(60);
                    GD.Print($"live: party A: line sent: {ph.SubmitChatLine("party line one from the asker")}");
                    await Frames(60 * 3);
                    PShot("chat_sent");
                    await Frames(60 * 8);
                    PShot("chat_both");
                    pl.SendParty(new Ms2.Net.Packets.PartyLeaveRequest());
                    await Joined(false, 30);
                    GD.Print($"live: party A: left, in party {pl.Party.IsInParty}");
                    GD.Print($"live: party A: line outside a party: {ph.SubmitChatLine("party line outside")}");
                    await Frames(60 * 3);
                    PShot("chat_no_party");
                }
                else
                {
                    await Box("invite", 120);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party B: joined {joined}");
                    await Frames(60 * 8);
                    PShot("chat_recv");
                    GD.Print($"live: party B: select {partyCmd}: {ph.SubmitChatLine(partyCmd)}");
                    await Frames(60);
                    GD.Print($"live: party B: line sent: {ph.SubmitChatLine("party line two from the answerer")}");
                    await Frames(60 * 4);
                    PShot("chat_both");
                    await Until(() => !pl.Party.IsInParty, 60 * 30);
                    await Frames(60 * 3);
                    PShot("chat_after_leave");
                }
            }
            else if (voteRun)
            {
                // MS2_LIVE_PARTY "askvote:<b>:<c>:<d>" (the leader) and "answervote:yes|no|target" (b and c vote, d is the one voted
                // out): the leader invites the three, the four are in one party; the leader picks "vote to kick" on d's slot menu
                // and answers the confirm box; b and c see the vote page and answer; the kick follows the votes (server's rule) and
                // d's window closes. Each step is logged with the party book and shot.
                string voteMode = pp.Length > 1 ? pp[1] : "";
                if (asker)
                {
                    string[] names = pp.Skip(1).ToArray();
                    foreach (var n in names)
                    {
                        UserBlock who = null;
                        await Until(() => (who = pl.FieldUsers().FirstOrDefault(u => u.Name == n)) != null, 60 * 180);
                        GD.Print($"live: party A: {n} {(who != null ? "is in the field" : "never came")}");
                    }
                    await Frames(120);
                    for (int i = 0; i < names.Length; i++)
                    {
                        ph.PartyLinkClick("inviteParty," + names[i]);
                        await Until(() => pl.Party.IsInParty && pl.Party.Members.Count == i + 2, 60 * 90);
                        GD.Print($"live: party A: invited {names[i]}, members {pl.Party.Members.Count}");
                        await Frames(60 * 3);
                    }
                    PShot("four");
                    long target = pl.Party.FindByName(names[^1])?.CharacterId ?? 0;
                    GD.Print($"live: party A: slot menu of {names[^1]}: {ph.PartySlotMenuOpen(target)}");
                    await Frames(60 * 3);
                    PShot("slot_menu");
                    GD.Print($"live: party A: vote to kick picked: {ph.PartySlotMenuPick(Ms2.Ui.Hud.PopupMenuController.VoteToKick)}");
                    await Box("kick_confirm", 20);
                    await Until(() => pl.Party.Vote != null, 60 * 20);
                    await Frames(60 * 3);
                    GD.Print($"live: party A: vote running {pl.Party.Vote != null}");
                    PShot("vote_started");
                    await Until(() => pl.Party.Vote != null && pl.Party.Vote.Yes.Count + pl.Party.Vote.No.Count >= 1, 60 * 90);
                    await Frames(60 * 2);
                    PShot("first_answer");
                    await Until(() => pl.Party.Members.Count < 4 || pl.Party.Vote == null, 60 * 90);
                    await Frames(60 * 3);
                    GD.Print($"live: party A: after the votes: members {pl.Party.Members.Count}, vote {(pl.Party.Vote != null ? "running" : "none")}");
                    PShot("vote_end");
                    await Frames(60 * 10);
                    PShot("vote_after");
                }
                else if (voteMode == "target")
                {
                    await Box("invite", 180);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party D: joined {joined}, window {ph.PartyWindowShown}");
                    await Frames(60 * 3);
                    PShot("party");
                    await Until(() => pl.Party.Vote != null, 60 * 240);
                    await Frames(60 * 3);
                    GD.Print($"live: party D: a vote is running: {pl.Party.Vote != null}");
                    PShot("vote_seen");
                    await Until(() => !pl.Party.IsInParty, 60 * 240);
                    await Frames(60 * 3);
                    GD.Print($"live: party D: kicked, in party {pl.Party.IsInParty}, window {ph.PartyWindowShown}");
                    PShot("kicked");
                }
                else
                {
                    bool yes = voteMode == "yes";
                    await Box("invite", 180);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party {role}: joined {joined}, window {ph.PartyWindowShown}");
                    await Until(() => pl.Party.Vote != null, 60 * 240);
                    await Frames(20);                                   // the vote runs out in seconds: answer at once
                    GD.Print($"live: party {role}: vote page: {pl.Party.Vote?.ShowsPage}");
                    PShot("vote_page");
                    await Frames(yes ? 10 : 40);
                    GD.Print($"live: party {role}: answer {(yes ? "yes" : "no")}: {ph.PartyVoteAnswer(yes)}");
                    await Frames(60 * 3);
                    PShot("answered");
                    await Until(() => pl.Party.Vote == null || pl.Party.Members.Count < 4, 60 * 120);
                    await Frames(60 * 3);
                    PShot("vote_end");
                }
            }
            else if (dungeonRun)
            {
                // MS2_LIVE_PARTY "dungeonroom:<room>:<portal id>": the open key opens the window and shuts it; the party link
                // "dungeonRoom,<room>" opens it on the room; the portal types 0xc (mode 3) and 0x11 and the portal's leave open and
                // close it. The state is logged and shot at each step.
                uint dRoom = pp.Length > 1 && uint.TryParse(pp[1], out var dr) ? dr : 0;
                int dPortal = pp.Length > 2 && int.TryParse(pp[2], out var dp) ? dp : 7;
                async Task Step(string what, Action act)
                {
                    try { act(); }
                    catch (Exception e) { GD.Print($"live: party {role}: {what}: threw {e}"); }
                    await Frames(240);
                    GD.Print($"live: party {role}: {what}: {ph.DungeonRoomText()}");
                    PShot(what);
                }
                await Step("key_open", () => ph.DungeonRoomKey());
                await Step("key_close", () => ph.DungeonRoomKey());
                await Step("link_room", () => ph.PartyLinkClick($"dungeonRoom,{dRoom}"));
                // MS2_LIVE_DUNGEON_ROOMS: more rooms (comma list) opened the same way, one shot each, to see several rooms' panels in one run
                foreach (var more in (TestHooks.Env(Hook.LIVE_DUNGEON_ROOMS) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    await Step($"link_{more.Trim()}", () => ph.PartyLinkClick($"dungeonRoom,{more.Trim()}"));
                // MS2_LIVE_DUNGEON_PICKS: rooms (comma list) picked in the open window's list, as a player clicks rooms of one group
                foreach (var pickRoom in (TestHooks.Env(Hook.LIVE_DUNGEON_PICKS) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    await Step($"pick_{pickRoom.Trim()}", () => GD.Print($"live: party {role}: pick {pickRoom.Trim()}: " +
                        (uint.TryParse(pickRoom.Trim(), out var pr) && ph.DungeonRoomPick(pr) ? "selected" : "not listed")));
                await Step("leave_close", () => pl.LeavePortal());
                await Step("portal_mode3", () => pl.OpenDungeonRoomDialogWithMode?.Invoke(dPortal, 3));
                await Step("portal_room", () => pl.OpenDungeonRoomDialogRoom?.Invoke((int)dRoom));
                await Step("portal_type8", () => pl.OpenDungeonRoomDialog?.Invoke(dPortal));
                await Step("leave_close2", () => pl.LeavePortal());
            }
            else if (pp[0] == "dungeonopen")
            {
                // MS2_LIVE_PARTY "dungeonopen:<room>": the three openers that are not portals, one shot and one log line each (the line
                // carries the window's group): the world map's dungeon icon on the room, a click on a type 8 portal mark of the minimap
                // (the field must have one; MS2_LIVE_MOVES warps there first) and the guild window's dungeon button.
                uint oRoom = pp.Length > 1 && uint.TryParse(pp[1], out var orr) ? orr : 0;
                async Task Open(string what, Func<string> act)
                {
                    string note = "";
                    try { note = act() ?? ""; }
                    catch (Exception e) { GD.Print($"live: party {role}: {what}: threw {e}"); }
                    GD.Print($"live: party {role}: {what}: {note} -> at once {ph.DungeonRoomText()}");   // before any frame: a server may drop the session
                    await Frames(4);
                    PShot(what + "_early");
                    await Frames(56);
                    GD.Print($"live: party {role}: {what}: {note} -> {ph.DungeonRoomText()}");
                    PShot(what);
                    await Frames(180);
                    GD.Print($"live: party {role}: {what}: 3 s later -> {ph.DungeonRoomText()}");
                }
                string Field() => $"field {pl.FieldId}";
                int wantField = int.TryParse(TestHooks.Env(Hook.LIVE_DUNGEON_FIELD), out var wf) ? wf : 0;
                if (wantField != 0) { await Until(() => pl.FieldId == wantField, 60 * 60); await Frames(300); }   // the warp has landed and the minimap is built
                GD.Print($"live: party {role}: dungeonopen start {Field()}");
                await Open("worldmap_icon", () => ph.WorldMapDungeonIcon(oRoom) ? "icon clicked" : "world map did not open");
                ph.CloseWorldMapLive();
                await Open("minimap_type8", () => ph.MinimapType8Click());
                ph.DungeonRoomKey();                                   // closes the window the click opened
                await Frames(60);
                await Open("guild_button", () => ph.GuildDungeonButton() ? "button pressed" : "guild window did not open");
            }
            else if (joinLink)
            {
                // MS2_LIVE_PARTY "joinlink:<helper|member>:<room>": one client clicks the chat link "joinPartyDungeonHelper" or
                // "joinPartyDungeonMember" for the room (party 1, a leader that is not the player) as the messenger's hyperLinkLeft runs
                // it. The notice or the yes / no box it gives is shot; the own record of the room is logged first. With
                // MS2_LIVE_PARTY_CMD set to a link text, that text is clicked instead.
                uint linkRoom = pp.Length > 2 && uint.TryParse(pp[2], out var lr) ? lr : 0;
                var rec = pl.DungeonRecordOf(linkRoom);
                GD.Print($"live: party {role}: records {pl.DungeonRecordCount}, room {linkRoom}: " +
                    (rec == null ? "no record" : $"total clears {rec.TotalClears} flags {rec.Flags}"));
                string link = TestHooks.Env(Hook.LIVE_PARTY_CMD)
                    ?? $"{(pp.Length > 1 && pp[1] == "member" ? "joinPartyDungeonMember" : "joinPartyDungeonHelper")},1,Nobody,{linkRoom}";
                ph.PartyLinkClick(link);
                await Frames(30);
                bool boxUp = MessageBoxLayer.Instance?.Shown == true;
                GD.Print($"live: party {role}: link {link}: box {(boxUp ? "shown" : "not shown")}");
                await Frames(60);
                PShot(boxUp ? "link_box" : "link_notice");
                if (boxUp) { MessageBoxLayer.Instance?.Click(1); await Frames(60); }
            }
            else if (frames)
            {
                // MS2_LIVE_PARTY "askframes:<name>" / "answerframes": the asker invites and the answerer accepts (no ready check, no kick);
                // then the asker sets its level (GM command: the own Level status event -> UpdateMemberLevel), kills the answerer and
                // itself (server's mode 0x13 for the member, the own Hp event for the asker) and watches the answerer's frame go
                // offline when the answerer quits: each step is logged with the party book and shot.
                if (asker)
                {
                    UserBlock who = null;
                    await Until(() => (who = pl.FieldUsers().FirstOrDefault(u => u.Name == partner)) != null, 60 * 120);
                    GD.Print($"live: party A: {partner} {(who != null ? "is in the field" : "never came")}");
                    await Frames(120);
                    ph.PartyLinkClick("inviteParty," + partner);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party A: invite answered, in party {joined}, window {ph.PartyWindowShown}");
                    await Frames(60 * 3);
                    PShot("party");
                    string own = TestHooks.Env(Hook.LIVE_CHAR) ?? "";
                    short level0 = pl.Party.Find(pl.CharacterId)?.User.Level ?? 0;
                    ph.SubmitChatLine("/player level " + (level0 + 7));
                    await Until(() => (pl.Party.Find(pl.CharacterId)?.User.Level ?? 0) != level0, 60 * 10);
                    await Frames(60 * 2);
                    PShot("own_level");
                    ph.SubmitChatLine("/kill player " + partner);
                    await Until(() => Other() != 0 && pl.Party.Find(Other()).User.TombType != 0, 60 * 10);
                    await Frames(60 * 2);
                    PShot("other_dead");
                    ph.SubmitChatLine("/kill player " + own);
                    await Until(() => (pl.Party.Find(pl.CharacterId)?.User.Hp ?? 1) == 0, 60 * 10);
                    await Frames(60 * 2);
                    PShot("own_dead");
                    await Until(() => pl.Party.Members.Any(m => m.Offline), 60 * 120);
                    await Frames(60 * 2);
                    GD.Print($"live: party A: a member went offline: {pl.Party.Members.Any(m => m.Offline)}");
                    PShot("other_offline");
                }
                else
                {
                    await Box("invite", 120);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party B: joined {joined}, window {ph.PartyWindowShown}");
                    await Frames(60 * 3);
                    PShot("party");
                    await Frames(60 * 20);
                    PShot("after_kills");
                    await Frames(60 * 10);
                    PShot("before_quit");
                    GD.Print("live: party B: quitting");
                }
            }
            else if (pp[0] is "askgiveup" or "answergiveup" or "watchgiveup")
            {
                // MS2_LIVE_PARTY "askgiveup:<name>:<room>" (the leader) and "answergiveup": the leader invites, the answerer accepts, the
                // leader makes the dungeon room for the party (the GM /dungeon command with --party); both follow it. The leader's
                // stage, its flag and the party window's give-up button are logged every 3 s for two minutes, with a shot at each change.
                if (asker)
                {
                    string gRoom = pp.Length > 2 ? pp[2] : "";
                    UserBlock who = null;
                    await Until(() => (who = pl.FieldUsers().FirstOrDefault(u => u.Name == partner)) != null, 60 * 120);
                    GD.Print($"live: party A: {partner} {(who != null ? "is in the field" : "never came")}");
                    await Frames(120);
                    ph.PartyLinkClick("inviteParty," + partner);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party A: invite answered, in party {joined}, window {ph.PartyWindowShown}, leader {pl.Party.LeaderId} self {pl.CharacterId}");
                    PShot("party");
                    // the room has a minimum level (and a gear score: a character without it is refused with a chat line): the GM level command first
                    ph.SubmitChatLine("/player level 60");
                    await Frames(180);
                    // and the gear score the room asks for (1000): one weapon of the data's gear score 58, rank 4 (a level 50 item) is worth
                    // far more than that; spawned with the GM item command, enchanted and put on with the equip request
                    const int gearItem = 15440088;
                    // the GM character's gear tab is full ("Your inventory is full."): two of its items destroyed first, for room
                    if (pl.Inventory != null)
                    {
                        int gearTab = pl.Inventory.TabOfItem(gearItem);
                        foreach (var cell in pl.Inventory.Cells(gearTab).Where(c => !c.Empty).Take(2).ToList())
                        {
                            pl.SendParty(new Ms2.Net.ItemInventoryDestroyRequest(cell.Uid));
                            GD.Print($"live: party A: bag tab {gearTab} item {cell.ItemId} destroyed for room");
                        }
                        await Frames(120);
                    }
                    ph.SubmitChatLine("/item " + gearItem + " --enchant 5");
                    await Until(() => pl.Items.All.Any(i => i.Id == gearItem), 60 * 10);
                    var gear = pl.Items.All.FirstOrDefault(i => i.Id == gearItem);
                    if (gear != null) pl.SendParty(new Ms2.Net.ItemEquipRequest(gear.Uid, 5, 0));
                    GD.Print($"live: party A: gear item {gearItem} {(gear != null ? "spawned and put on" : "never arrived")}");
                    await Frames(180);
                    // the member is geared by its own client in the same time: wait for it before the party's room is asked for
                    await Frames(60 * 20);
                    bool typed = ph.SubmitChatLine("/dungeon " + gRoom + " --party");
                    GD.Print($"live: party A: /dungeon {gRoom} --party {(typed ? "typed" : "no chat window")}");
                }
                else if (pp[0] == "answergiveup")
                {
                    // the first box can be the opening cut scene's skip question (answered yes); the invite comes after it
                    await Box("invite", 120);
                    if (!pl.Party.IsInParty) await Box("invite", 120);
                    bool joined = await Joined(true, 60);
                    GD.Print($"live: party B: joined {joined}, window {ph.PartyWindowShown}");
                    // the party's room is made only when every member passes its enter limits (the server names the blocking member's
                    // limit): the member gets the room's level and gear score too, the same way as the leader
                    ph.SubmitChatLine("/player level 60");
                    await Frames(180);
                    ph.SubmitChatLine("/item 15440088 --enchant 5");
                    await Until(() => pl.Items.All.Any(i => i.Id == 15440088), 60 * 10);
                    var memberGear = pl.Items.All.FirstOrDefault(i => i.Id == 15440088);
                    if (memberGear != null) pl.SendParty(new Ms2.Net.ItemEquipRequest(memberGear.Uid, 5, 0));
                    GD.Print($"live: party B: gear item 15440088 {(memberGear != null ? "spawned and put on" : "never arrived")}");
                }
                string last = "";
                bool enteredRoomField = false;
                for (int t = 0; t < 40; t++)
                {
                    await Frames(180);
                    var st = pl.Stage;
                    var gHud = tree.CurrentScene as Ui.HudScene;      // the field move rebuilt the HUD: ph is the old one
                    string now = $"stage {(st == null ? "none" : $"room {st.Room?.Id} stage {st.Stage} flag {st.Flag}")}, in party {pl.Party.IsInParty}, leader {pl.Party.LeaderId} self {pl.CharacterId}, window {gHud?.PartyWindowShown}, giveup button {gHud?.PartyGiveUpShown}, field {pl.FieldId}";
                    GD.Print($"live: party {role}: t={t * 3}s {now}");
                    // the leader stands in the room's lobby (the server moved it there): its first field entered with RoomDungeon 9 (the portal request), as the
                    // roomfield step does, once; the give-up trigger runs in that field
                    if (asker && !enteredRoomField && pl.FieldId != 2000001 && st == null)
                    {
                        enteredRoomField = true;
                        pl.SendParty(new Ms2.Net.Packets.RoomDungeonPortalRequest());
                        GD.Print($"live: party A: room field entry sent from field {pl.FieldId}");
                    }
                    if (now != last)
                    {
                        last = now;
                        if (!string.IsNullOrEmpty(partyShots))
                            flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(partyShots, $"{role}_t{t * 3:D3}.png"));
                    }
                }
            }
            else if (asker)
            {
                UserBlock who = null;
                await Until(() => (who = pl.FieldUsers().FirstOrDefault(u => u.Name == partner)) != null, 60 * 120);
                GD.Print($"live: party A: {partner} {(who != null ? "is in the field" : "never came")}");
                await Frames(120);
                PShot("before");
                ph.PartyLinkClick("inviteParty," + partner);
                bool joined = await Joined(true, 60);
                GD.Print($"live: party A: invite answered, in party {joined}, window {ph.PartyWindowShown}");
                PShot("party");
                // the ready check: the popup menu's entry sends this; each side answers the box the start opens
                pl.SendParty(new Ms2.Net.Packets.PartyReadyCheckRequest());
                await Box("ready", 20);
                await Frames(60 * 4);
                PShot("ready_marks");
                await Frames(60 * 12);
                PShot("ready_end");
                // the lead goes to the answerer
                long other = Other();
                pl.SendParty(new Ms2.Net.Packets.PartyLeaderChangeRequest(partner));
                await Until(() => pl.Party.LeaderId == other, 60 * 20);
                GD.Print($"live: party A: leader is now {pl.Party.LeaderId} (answerer {other})");
                await Frames(60);
                PShot("leader_changed");
                await Until(() => !pl.Party.IsInParty, 60 * 60);
                await Frames(120);
                GD.Print($"live: party A: after the kick: in party {pl.Party.IsInParty}, window {ph.PartyWindowShown}");
                PShot("kicked");
                // round two: invite again and leave
                await Frames(60 * 5);
                ph.PartyLinkClick("inviteParty," + partner);
                joined = await Joined(true, 60);
                GD.Print($"live: party A: second invite, in party {joined}");
                PShot("party2");
                await Frames(60 * 3);
                pl.SendParty(new Ms2.Net.Packets.PartyLeaveRequest());
                await Joined(false, 30);
                GD.Print($"live: party A: left, in party {pl.Party.IsInParty}, window {ph.PartyWindowShown}");
                PShot("left");
            }
            else
            {
                await Box("invite", 120);
                bool joined = await Joined(true, 60);
                GD.Print($"live: party B: joined {joined}, window {ph.PartyWindowShown}");
                PShot("party");
                await Box("ready", 40);
                await Frames(60 * 4);
                PShot("ready_marks");
                await Frames(60 * 12);
                PShot("ready_end");
                long self = pl.CharacterId;
                await Until(() => pl.Party.LeaderId == self, 60 * 40);
                GD.Print($"live: party B: leader is now {pl.Party.LeaderId} (self {self})");
                await Frames(60);
                PShot("leader_changed");
                long other = Other();
                GD.Print($"live: party B: kicking {other}");
                pl.SendParty(new Ms2.Net.Packets.PartyKickRequest(other));
                await Frames(60 * 3);
                PShot("kicked_other");
                await Box("invite", 120);
                joined = await Joined(true, 60);
                GD.Print($"live: party B: second join {joined}");
                PShot("party2");
                await Until(() => pl.Party.Members.Count < 2 || !pl.Party.IsInParty, 60 * 60);
                await Frames(120);
                PShot("after_leave");
            }
        }
        await Frames(60 * hold);
        bool ok = flow.Current == GameFlow.State.Game;
        GD.Print(ok ? "live: auto run done" : "live: auto run failed");
        // the end of the run quits as the system menu does (GameFlow.QuitNow): RequestQuit(1) is written, and the connection closed, before the process ends,
        // so the server frees the session; a stuck socket holds the end for a second
        if (ok && Instance?.SendRequestQuitAndDisconnect() is { } flushed)
            await System.Threading.Tasks.Task.WhenAny(flushed, System.Threading.Tasks.Task.Delay(1000));
        tree.Quit(ok ? 0 : 1);
        return;

        static void Key(Godot.Key key, bool down) =>
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
        async System.Threading.Tasks.Task ProbeUnderCover(int n)
        {
            await Until(() => Ms2.Ui.FieldMoveCover.Up, 60 * 10);
            if (!Ms2.Ui.FieldMoveCover.Up) { GD.Print($"live: move {n}: probe: the cover never came up"); return; }
            Key(Godot.Key.Up, true);
            Key(Godot.Key.I, true); Key(Godot.Key.I, false);
            int frames = 0, inputFrames = 0, movedFrames = 0, inventoryFrames = 0, players = 0;
            var seen = new Dictionary<ulong, Vector3>();
            var notes = new List<string>();
            while (Ms2.Ui.FieldMoveCover.Up && frames < 60 * 120)
            {
                await Frames(1);
                if (!Ms2.Ui.FieldMoveCover.Up) break;      // the frame the cover went down is the field's
                frames++;
                if (tree.CurrentScene is Ui.HudScene h && h.InventoryOpen) inventoryFrames++;
                bool input = false, moved = false;
                foreach (var node in tree.GetNodesInGroup(Player.Group))
                {
                    if (node is not Player pl || !IsInstanceValid(pl) || !pl.IsInsideTree()) continue;
                    var id = pl.GetInstanceId();
                    var now = pl.GlobalPosition;
                    if (!seen.TryGetValue(id, out var at)) players++;
                    seen[id] = now;
                    // a walk step: across the ground (a fall or the arrival's placement is not input), under a teleport's size
                    var step = new Vector2(now.X - at.X, now.Z - at.Z).Length();
                    bool walk = at != default && step > 0.05f && step < 50f;
                    bool held = pl.Input2 != Vector2.Zero || pl.MouseInput != Vector2.Zero || pl.JumpHeld;
                    if (held) input = true;
                    if (walk) moved = true;
                    if ((held || walk) && notes.Count < 6)
                        notes.Add($"f{frames} {id % 10000}: input {pl.Input2}/{pl.MouseInput}/{pl.JumpHeld} step {step:F2} dy {now.Y - at.Y:F2} state {pl.State}");
                }
                if (input) inputFrames++;
                if (moved) movedFrames++;
            }
            // the cover is down: the same held key now moves the player
            var after = tree.GetFirstNodeInGroup(Player.Group) as Player;
            var start = after?.GlobalPosition ?? Vector3.Zero;
            await Frames(45);
            float walked = after != null && IsInstanceValid(after) ? after.GlobalPosition.DistanceTo(start) : -1;
            Key(Godot.Key.Up, false);
            await Frames(10);
            GD.Print($"live: move {n}: probe under the cover {frames} frames ({players} player(s)): input reached a player in "
                     + $"{inputFrames}, a player walked in {movedFrames}, the inventory was open in {inventoryFrames}; "
                     + $"after the cover the held key moved the player {walked:F0} units");
            foreach (var x in notes) GD.Print($"live: move {n}: probe {x}");
        }
    }
#endif
}
