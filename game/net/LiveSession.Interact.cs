using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live field's interact objects (WorldService m_678, OnInteractObject 0x63, InteractAction / GatheringAction /
/// StateInteraction, <see cref="LiveInteractObjects"/>). Created per RequestFieldEnter and attached once the field's
/// xblock entities are loaded, mirroring <see cref="Portals"/>.
/// </summary>
public partial class LiveSession
{
    /// <summary>PC::GetMasteryGrade (@0x1416627d0, pc.cpp:2153), also the quest condition's vfunc_o10_14 (questmanager_2.cpp:509-514):
    /// CMasteryTable::Grade of the own exp; 0 for a type outside 0..11.</summary>
    public int MasteryGradeOf(int masteryType) =>
        (uint)masteryType >= Ms2.Ui.MasteryData.Types ? 0 : MasteryRecipesNow.Grade(masteryType, MasteryExpOf(masteryType));

    /// <summary>PC::GetMasteryGrade's exp (PC::GetMastery): the mastery packet's value, else the character's own block.</summary>
    uint MasteryExpOf(int masteryType) => Mastery.Loaded ? Mastery.Get(masteryType)
        : Me.User?.Mastery is { } block && (uint)masteryType < (uint)block.Length ? (uint)block[masteryType] : 0;

    Ms2.Ui.Items.MasteryRecipeTable MasteryRecipesNow =>
        MasteryTable ?? Ms2.Ui.GameTables.Shared(PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).MasteryRecipes;

    /// <summary>CInteractGatheringObject::vfunc_7's recipe checks (interactobject.cpp:1521-1530).</summary>
    public bool CanGatherRecipeOf(int recipeId) =>
        MasteryRecipesNow.CanGather(recipeId, MasteryExpOf, q => Quests.Get((int)q)?.State == 1);

    public LiveInteractObjects InteractObjects { get; private set; }
    Func<bool> inInteractionStateFn;
    bool InInteractionStateNow() => InteractObjects is { IsInInteraction: true };
    Ms2.Ui.InteractDisplayRanking displayRanking;
    /// <summary>The ranking boards' fill (CInteractDisplayImage::GetURLFromGameRanking -> ApplyRankEntry), per field.</summary>
    public Ms2.Ui.InteractDisplayRanking DisplayRanking => displayRanking ??= NewDisplayRanking();

    Ms2.Ui.InteractDisplayRanking NewDisplayRanking()
    {
        var r = new Ms2.Ui.InteractDisplayRanking(GameRanking, () => (long)Time.GetTicksMsec())
        {
            GuildMarkPath = (guildId, key) => ProfileImageService.Marks.Path(guildId, key, ""),        // FUN_141029590(guild, key, name, "")
            ProfileImagePath = (charId, key) => ProfileImageService.Images.Path(charId, key, true),     // FUN_141028be0(character, key, 1, name)
        };
        // a download's end draws the picture on the boards that show it (ProcessResult -> FUN_1414017b0 with the file)
        ProfileImageService.Marks.Ready += boardMarksReady = (guildId, key) => r.PictureArrived(true, guildId, key);
        ProfileImageService.Images.Ready += boardImagesReady = (charId, key) => r.PictureArrived(false, charId, key);
        return r;
    }
    Ms2.Ui.GuildPosterObjects guildPosters;
    /// <summary>The guild house posters' fill (CInteractGuildPosterObject::UpdatePoster), updated by the guild packet that changes
    /// a poster (CGuildManager::UpdateGuildPoster) and once when the field registers them.</summary>
    public Ms2.Ui.GuildPosterObjects GuildPosters => guildPosters ??= NewGuildPosters();

    Ms2.Ui.GuildPosterObjects NewGuildPosters()
    {
        var p = new Ms2.Ui.GuildPosterObjects
        {
            PosterKey = id => Guilds.PosterKey(id),
            Blocked = key => GameOptions.Blind.IsBlocked(5, key),
            Exists = name => name.Length > 0 && Godot.FileAccess.FileExists(ProfileImageService.PosterDir + name),
            FeatureEnabled = id => Guilds.FeatureEnabled(id),
            Objects = () => InteractObjects?.All ?? (IReadOnlyList<LiveInteractObject>)Array.Empty<LiveInteractObject>(),
            Host = () => ProfileImageService.Marks.Host,
        };
        Guilds.PosterChanged += (id, show) => p.UpdateGuildPoster(id, show);
        p.DownloadRequested += (key, url, name) => ProfileImageService.FetchPoster(key, url, name, ok => p.Downloaded(key, ok));
        return p;
    }
    /// <summary>The boards' Ready handlers on the static picture services, removed when the session leaves (_ExitTree).</summary>
    Action<long, string> boardMarksReady, boardImagesReady;
    /// <summary>The field's interact draws (World.FieldInteractDraws.Apply): each object state change, set while the field is up.</summary>
    public Action<LiveInteractObject> InteractStateDrawn;
    /// <summary>The field's interact draws (World.FieldInteractDraws.Remove): an object removed (InteractObject mode 10).</summary>
    public Action<LiveInteractObject> InteractRemoved;
    /// <summary>Each object state change and each object removed, for the other readers (the minimap's RefreshNamedObject,
    /// WorldService::FUN_141bc6af0, and RemoveNamedObject).</summary>
    public event Action<LiveInteractObject> InteractChanged, InteractGone;
    /// <summary>The field's interact draws (World.FieldInteractDraws.Effect): a result's success effect (true, kept) or a remove's
    /// one-shot (false).</summary>
    public Action<LiveInteractObject, string, bool> InteractEffect;
    /// <summary>The field's interact draws (World.FieldInteractDraws.StateEffect): a state effect a quest change shows or clears.</summary>
    public Action<LiveInteractObject, string> InteractStateEffect;
    /// <summary>The field's interact draws (World.FieldInteractDraws.ReactionEffect): the interaction state's effect up at an object
    /// (true) or stopped (false).</summary>
    public Action<LiveInteractObject, string, bool> InteractReactionEffect;
    /// <summary>The field's interact draws (World.FieldInteractDraws.ReactObjectAni): a mesh object's row reactObjectAni.</summary>
    public Action<LiveInteractObject, string> InteractReactObjectAni;
    /// <summary>The action key's pick gained or lost its outline (CInteractObject::SetVisible, <see cref="IInteractHost.OnHighlightChanged"/>).</summary>
    public Action<LiveInteractObject, bool> InteractHighlight;
    /// <summary>The action key's pick changed (UIGuildFlagTooltip::HideTooltip) or picked an object by name
    /// (UIGuildFlagTooltip::ShowTooltip), <see cref="IInteractHost.HideFlagTooltip"/>.</summary>
    public Action InteractFlagTooltipHide;
    public Action<string> InteractFlagTooltipShow;
    /// <summary>The HUD's dialogs by swf name (a UI interact object's message, CInteractUIObject::vfunc_2): open the one the
    /// name finds with the value, its ui class id or 0; whether one is closed; close one. Unset: nothing opens.</summary>
    public Func<string, string, int> InteractUiDialog;
    public Func<int, bool> InteractUiDialogClosed;
    public Action<int> InteractUiDialogClose;
    /// <summary>CUgcManager::OpenGuildPosterUpload(object name, house poster id): the HUD's upload; unset, nothing opens.</summary>
    public Action<string, int> GuildPosterUpload;
    /// <summary>The field npcs InteractNpcAction (key 0x11) reads and its StateInteractionNpc cast; RemoteLayer fills it.</summary>
    public LiveInteractNpc InteractNpcs { get; private set; }
    bool npcPolled;
    /// <summary>The HUD's casting bar (UICastingBar 0x4e72); set by HudScene while the field HUD is up.</summary>
    public CastingBarController CastingBar;
    /// <summary>Cross-channel/field interact notices (FUN_1412751b0); the HUD sets it when chat is up.</summary>
    public Action<string> ChatNoticeSink;
    /// <summary>GetItemRank: an item's own rank from the item table; the HUD sets it with its tables.</summary>
    public Func<int, int> ItemRank;
    public int InteractSends { get; private set; }
    /// <summary>Whether an item id is in the item data (CItem::FUN_140523c40); the HUD sets it with its tables. Unset:
    /// every id is taken as an item.</summary>
    public Func<int, bool> ItemExists;
    /// <summary>The local pc's held item (PC::m_spItem1040): set by InteractObject mode 15, let go by SendRequestCube and
    /// ResponseCube 0x12. A new field makes a new pc, so it starts empty.</summary>
    public readonly HeldItem HeldItem = new();
    /// <summary>The housing globals ResponseCube 0x27 / 0x35 / 0x37 set; the owner part is cleared at each ServerEnter
    /// (FUN_14092f420, scenestategame.cpp:2070).</summary>
    public readonly HousingState Housing = new();

    /// <summary>MyPC's UserUGCMapInfo (GetUGCMapInfo / SetUGCMapInfo / HasNoHome), filled by ResponseCube mode 0x14.</summary>
    public readonly Ms2.Ui.OwnHome Home = new();
    /// <summary>MyPC m_n1640 (ResponseCube 0x22): the map UISystemMenuDialog::LeaveHome names, 0 for none. The client builds a new MyPC at
    /// the own FieldAddUser (CSceneStateGame::OnAddUser, scenestategame.cpp:11119), so the value lasts one field: cleared where the
    /// own pc is dropped.</summary>
    public int HomeReturnMap;

    Ms2.Ui.Hud.CubeBill billState;
    /// <summary>UIUGCCubeBillDialog's statics (s_pending, s_cost) with the packets that ask for and answer a bill (ResponseCube 0x24 / 0x43).</summary>
    public Ms2.Ui.Hud.CubeBill Bill => billState ??= new Ms2.Ui.Hud.CubeBill { Send = Send };
    /// <summary>CubeMapInformationService's home option rows (ResponseCube 0x2a / 0x2b); read by the home option dialog's host.</summary>
    public readonly Ms2.Ui.HomeOptionRows HomeRows;   // a view over fieldEntry.CubeMap's f368 / f378 (the one store the client keeps)   // reset at GameToLogin (OnGameToLogin) and at each field teardown (FieldEntry.CubeServiceCleared) (FUN_1410b76a0 @0x1410b76a0 calls FUN_1410d0310; its caller is not traced)

    /// <summary>The home save slot dialog's UpdateSlots after a save reply (ResponseCube 0x2e / 0x40); the dialog subscribes while it lives.</summary>
    public event Action SaveSlotsUpdated;

    /// <summary>After ResponseCube 0x14 stored the local player's home info (the changed flag UIUGCEventDispatcher::vfunc_7 gets).
    /// The client then asks the house visit question when the player has a home (scenestategame.cpp:10231-10236).</summary>
    public event Action<bool> HomeInfoApplied;
    /// <summary>ResponseCube 4 with a local player: UIUGCEventDispatcher::vfunc_5, the plot window's contract effect.</summary>
    public event Action HomeContracted;
    /// <summary>ResponseCube 7: UIUGCEventDispatcher vfunc_6 (the plot was given up; the game menu and the minimap listen).</summary>
    public event Action HomeForfeited;
    /// <summary>A resize answer without error (scenestategame.cpp:10405-10550): the resize dialog's fill (FUN_140c2bf40 / FUN_140c2bf70).</summary>
    public event Action HomeResized;
    /// <summary>ResponseCube 0x27 applied (scenestategame.cpp:10560-10590): the housing point dialog's RefreshInfo (FUN_140fae0d0).</summary>
    public event Action HousingGradeChanged;
    /// <summary>The talk's ToggleSellUgcMapDialog (cinematiccomponent.cpp:1191): ToggleDialog(0x4e82).</summary>
    public event Action HomeSellToggled;
    /// <summary>LoadUgcMap in the loaded field set the cube map's owner and plot mode (scenestategame.cpp:2247-2264); the HUD's
    /// game scene open list waits for it (its scene movie loads after the field, uiservice.cpp:759-765).</summary>
    public event Action UgcMapHomeSet;
    public void RaiseHomeSellToggled() => HomeSellToggled?.Invoke();
    /// <summary>The game event list's interact object shutdowns (GameEvent 0xB2, CGameEventValueManager
    /// ShutdownInteractObjectId); kept across fields, cleared with a new game scene.</summary>
    public readonly InteractObjectShutdowns InteractShutdowns = new();
    /// <summary>The game event list's construction sets (GameEventMassiveConstructionEvent / IgnoreConstructionLockEvent into
    /// CGameRule); kept across fields, cleared with a new game scene.</summary>
    public readonly ConstructionEvents Construction = new();
    /// <summary>The game event list's special ability hot times (GameEventSAHotTime / PCBangSAHotTime into CGameRule's
    /// sums); kept across fields, cleared with a new game scene.</summary>
    /// <summary>The running premium market sale events (CShopEventManager), for the shop's prices.</summary>
    public readonly Ms2.Ui.Shop.ShopSaleEvents SaleEvents = new();
    /// <summary>CGameEventValueNpcShopGivePoint and CGameEventValueNpcShopResetPriceSale: the npc shop events by shop id.</summary>
    public readonly Ms2.Ui.Shop.NpcShopEventValues NpcShopEvents = new();
    /// <summary>The running beauty shop sale events (GameEventSaleBeautyShop into CGameRule m_158), for the beauty shop's fee.</summary>
    public readonly Ms2.Ui.BeautyShopSales BeautySales = new();
    /// <summary>Active SaleEnchant and EnchantRate events (CGameRule::GetSaleEnchantRate / FUN_14047e370).</summary>
    public readonly Ms2.Ui.Items.ItemEnchantEvents EnchantEvents = new();
    /// <summary>The guild game events' rates (CGameEventValueManager GuildSkillSale, GuildPersonalSkillSale, GuildExp), for the guild dialog and book.</summary>
    public readonly Ms2.Ui.GuildGameEvents GuildEvents = new();
    /// <summary>The game rule's meso revival events and flags (CGameRule m_2f0, m_368, m_36c), the revival dialog's flat meso rule.</summary>
    public readonly Ms2.Ui.MesoRevivalRule MesoRevivals = new();
    /// <summary>The game event list's MasteryReduce rate (CGameEventValueManager MasteryReduce), the gathering cast's time and
    /// caption; kept across fields, cleared with a new game scene.</summary>
    public readonly Ms2.Ui.MasteryReduceRule MasteryReduce = new();
    /// <summary>The game event list's lapenshard upgrade sale rates (GameEventSaleLapenshardUpgradeRGB into CGameRule m_f38), the
    /// upgrade page's sale rate; kept across fields, cleared with a new game scene.</summary>
    public readonly Ms2.Ui.LapenshardUpgradeSaleRule LapenshardUpgradeSales = new();
    /// <summary>The game event list's gem upgrade, pet compose and remake sale rates (SaleGemStoneUpgrade, PetComposeSale and
    /// SaleRemake into CGameRule m_588, m_e78 and m_568), the socket and pet windows' sale rates; kept across fields, cleared with a
    /// new game scene.</summary>
    public readonly Ms2.Ui.GameRuleSales GameRuleSales = new();
    /// <summary>The game event list's housing contract and extension sale rates (GameEventUGCMapContractSale /
    /// GameEventUGCMapExtensionSale into CGameRule m_6b0 / m_6d0), the plot prices' sale rates; kept across fields, cleared with
    /// a new game scene.</summary>
    public readonly Ms2.Ui.UgcMapSaleRule UgcMapSales = new();
    /// <summary>CGameRule::m_transferItemBound from the TransferItemBound events (FUN_140a6a0d0, the account-wide skin rule).</summary>
    public readonly Ms2.Ui.TransferItemBoundRule TransferItemBound = new();
    /// <summary>The game event list's exchange scroll sale rates (GameEventExchangeScrollSale into
    /// CGameEventValueExchangeScrollSale), the exchange scroll price's discount; kept across fields, cleared with a new game scene.</summary>
    public readonly Ms2.Ui.ExchangeScrollSaleRule ExchangeScrollSales = new();
    /// <summary>The game event list's EventFieldPopup events and CUIService's event field (the enter event field button); kept
    /// across fields, cleared with a new game scene.</summary>
    public readonly Ms2.Ui.EventFieldPopups EventFieldPopups = new();

    /// <summary>The game event list's ShutdownFunctionItem / ShutdownSkillItem item ids (Ms2.Ui.ShutdownItems).</summary>
    public readonly Ms2.Ui.ShutdownItems ShutdownItems = new();
    /// <summary>The game event list's SaleItemsRestricted item ids (Ms2.Ui.SaleItemsRestricted).</summary>
    public readonly Ms2.Ui.SaleItemsRestricted SaleItemsRestricted = new();
    /// <summary>The game event list's QuestAdditionalReward rates (Ms2.Ui.QuestAdditionalRewards), read by the quest reward toasts.</summary>
    public readonly Ms2.Ui.QuestAdditionalRewards QuestRewards = new();
    /// <summary>The game event list's LevelUpPackage (Ms2.Ui.LevelUpPackageRule, CGameRule m_b40 / m_b48): the level-up package dialog's quests.</summary>
    public readonly Ms2.Ui.LevelUpPackageRule LevelUpPackage = new();
    /// <summary>The game event list's BlueMarble (CGameRule's blue marble event context): the board reward table of the blue marble window.</summary>
    public readonly Ms2.Ui.BlueMarbleEventRule BlueMarble = new();
    /// <summary>The stamp events of the game event list (CGameRule::GetStampEvent).</summary>
    public readonly Ms2.Ui.StampEvents StampEvents = new();
    Func<int, bool> stampFlag;
    /// <summary>CGameRule::GetStampEvent(DAT_143ab2fc0): the attend flag of a key is FUN_140482280(key, false), the event user value
    /// list 0's flag.</summary>
    public Ms2.Net.Packets.StampEventEvent StampEvent() =>
        StampEvents.Get(stampFlag ??= key => UserValues.GetBool(0, key, 0, false));
    /// <summary>CQuestManager's stamp check (questmanager_2.cpp:572-574): false without a stamp event, else whether one of its stamps
    /// is the quest's (StampEventContext::HasStamp).</summary>
    public bool HasStamp(int questId) => StampEvent() is { } e && Ms2.Ui.StampEvents.HasStamp(e, questId);
    /// <summary>The running attend gift events and the character's started-event times (UIAttendGiftDialog's data).</summary>
    public readonly Ms2.Ui.AttendEvents Attend = new();
    /// <summary>CGameEventValueMentoring: the running mentoring event's context (GameEventReturnUser).</summary>
    public readonly Ms2.Ui.MentoringEventValue MentoringValue = new();
    /// <summary>CGameEventValueCoupleDance: the running couple dance event's context.</summary>
    public readonly Ms2.Ui.CoupleDanceEventValue CoupleDanceValue = new();
    /// <summary>CGameEventValueStarShop, the star shop npc of the running GameEventStarShop (FindNpcData of it: IsStarPointEventActive).</summary>
    public readonly Ms2.Ui.StarShopEventValue StarShop = new() { NpcKnown = PetNpcKnown };
    /// <summary>CGameRule's user condition texts (SetUserConditionText / RemoveUserCondition), from the UserCondition game events.</summary>
    public readonly Ms2.Ui.UserConditionTexts UserConditions = new();
    /// <summary>The running ItemBox game events by field (CGameEventValueItemBox).</summary>
    public readonly Ms2.Ui.ItemBoxEvents ItemBoxes = new();
    /// <summary>The GameEventUserValue packet's two tables (DAT_143ab2fc0, DAT_143ab3010) and their listeners.</summary>
    public Ms2.Ui.GameEventUserValues UserValues => userValues ??= new Ms2.Ui.GameEventUserValues(() => ServerTime);
    Ms2.Ui.GameEventUserValues userValues;
    public readonly SpecialAbilityHotTimes HotTimes = new(PerMilleAbility);
    /// <summary>CGameRule's scrolling notice texts and link (the StringBoard, StringBoardLink and hot time game events), the upper HUD's ticker.</summary>
    public Ms2.Ui.GameNotices Notices => notices ??= new Ms2.Ui.GameNotices(BoardText);
    Ms2.Ui.GameNotices notices;
    static string BoardText(int id)
    {
        try { return GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).StringTableText(0x40, id); }
        catch (Exception e) { GD.PushWarning($"live: stringboardtext: {e.Message}"); return ""; }
    }
    static Func<int, bool> perMilleAbility;
    /// <summary>FUN_14081dcd0 (specialability.cpp:467) over the shared data: the special ability is a rate.</summary>
    internal static bool PerMilleAbility(int type)
    {
        try { return (perMilleAbility ??= GameTables.SpecialAbilityPerMille(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)))(type); }
        catch (Exception e) { GD.PushWarning($"live: special ability table: {e.Message}"); return false; }
    }

    /// <summary>A telescope was used for the first time (its interact row id).</summary>
    public event Action<int> TelescopeFound;

    void NewFieldInteractObjects(int mapId)
    {
        InteractObjects?.CancelCast();
        displayRanking?.Clear();     // the old field's boards stop waiting for their rankings
        InteractObjects?.Release();     // the old field's objects go: an active telescope's dtor skips its view
        HeldItem.Release();
        InteractNpcs ??= new LiveInteractNpc(new InteractNpcHost(this)) { Held = HeldItem };
        InteractNpcs.Clear();
        npcPolled = false;
        taxiPolled = false;
        holdPolled = false;
        ClearQuestUserFind();
        ClearPullWeapon();
        TaxiAction.Attach(null);
        AttachTreeWateringField(null);
        AutoFindFieldLeave();   // FUN_1409f1de0 and the OnceCallbackTimer's Clear (worldservice_1.cpp:9988-9989)
        var packs = PackSet.Shared(Settings.DataDir);
        InteractObjectTable tbl = null;
        try { tbl = InteractObjectTable.Shared(packs); }
        catch (Exception e) { GD.Print($"live: interact object table unavailable ({e.Message})"); }
        InteractObjects = new LiveInteractObjects(new InteractHost(this, mapId), tbl, sharedGatherCounts: Mastery.Gathering, sharedCollectedIds: Me.UsedInteractIds) { Held = HeldItem, MasteryReduce = MasteryReduce, SingleNameInteract = game?.Profile.IsGms2 == true, RecipeGathered = OnInteractGathered };
        InteractObjects.TelescopeFound = id => TelescopeFound?.Invoke(id);
    }

    /// <summary>Binds the loaded field's xblock MS2InteractObject, MS2Breakable and MS2Liftable entities and applies any held
    /// 0x63, Breakable and Liftable messages.</summary>
    public void AttachInteractObjects(string xblock, IReadOnlyList<FieldEntity> entities)
    {
        attachedField = (xblock, entities);
        if (InteractObjects == null || InteractObjects.Attached) return;
        string want = null;
        try { want = FieldData.FindById(PackSet.Shared(Settings.DataDir), fieldEntry.Current?.MapId ?? 0)?.XBlock; } catch { }
        bool same = want != null && string.Equals(want, xblock, StringComparison.OrdinalIgnoreCase);
        InteractObjects.Attach(same ? entities : Array.Empty<FieldEntity>());
        DisplayRanking.StartAll(InteractObjects.All);   // CInteractDisplayImage::vfunc_1 (@0x141400670): the boards ask for their rankings
        // the field load's breakables loop (worldservice_1.cpp:6757-6768); the Breakable updates held since the field enter follow
        if (Breakables.Holding) Breakables.AttachField(same ? entities : null);
        // the liftables loop (worldservice_1.cpp:6771-6786); the Liftable updates held since the field enter follow
        if (Liftables.Holding) Liftables.AttachField(same ? entities : null);
        // the vibrate objects loop (worldservice_1.cpp:6819-6866); the Vibrate messages held since the field enter follow
        if (Vibrates.Holding) Vibrates.AttachField(same ? entities : null, (uint)ServerTick);
        // the liftable target boxes loop (worldservice_1.cpp:6788-6801)
        LiftTargets.AttachField(same ? entities : null);
        TaxiAction.Attach(same ? entities : null);
        AttachTreeWateringField(same ? entities : null);   // TreeWateringAction's FindEntityByName(tree name)
        AttachUgcBanners(same ? entities : null);          // WorldService::RebuildUgcBanners (0xc7f9dd65)
        AutoFindStationsAttached();
        GD.Print($"live: interact objects attached to xblock {xblock}{(same ? "" : $" (different xblock: no entities)")}: {InteractObjects.All.Count} registered, {Breakables.Count} breakables, {Liftables.Count} lifts, {LiftTargets.Count} lift targets, {LiftTargets.Guides.Count} target guides, {Vibrates.Count} vibrate objects");
    }

    /// <summary>Live-check log line for an inbound InteractObject packet, or null for silent modes.</summary>
    internal static string InteractObjectLogLine(InteractObjectMessage m)
    {
        if (m == null) return null;
        if (m.Mode == InteractObjectMessage.ModeStates)
            return $"live: InteractObject mode 8 ({m.Entries?.Count ?? 0} states)";
        if (m.Mode is InteractObjectMessage.ModeState or InteractObjectMessage.ModeAdd or InteractObjectMessage.ModeRemove or InteractObjectMessage.ModeResult or InteractObjectMessage.ModeMessage)
            return $"live: InteractObject mode {m.Mode} name '{m.Name}' kind {m.Kind} state {m.State} result {m.Result}";
        return null;
    }

    void OnInteractObject(InteractObjectMessage m)
    {
        if (InteractObjects == null) return;
        InteractObjects.Apply(m);
        if (LiveCheck && InteractObjectLogLine(m) is { } line) GD.Print(line);
    }

    /// <summary>CInteractGatheringObject::vfunc_2 (interactobject.cpp:1475-1476): LiveInteractObjects shares
    /// Mastery.Gathering directly (g_143ab3150), so this callback only refreshes UIMasteryDialog without re-adding.</summary>
    void OnInteractGathered(int recipeId, int count)
    {
        if (MasteryRecipesNow.Find(recipeId) is { } r)
            HomemadeMasteryPending?.Invoke(r.Type);
    }

    /// <summary>
    /// CSceneStateGame::OnSetCraftMode (@0x141723410, scenestategame.cpp:7827-7851): the pc by id, nothing if it is missing or
    /// dead (:7832-7835), then PC::vfunc_135 with the cube mode, the craft mode and the item (0, 0 and none with mode 0).
    /// Another pc's goes to <see cref="RemoteLayer.SetCraftMode"/>.
    /// A pc not in the cube mode yet goes to StateIdle, or StateFall while its model is not in (PC::vfunc_135's vfunc_59,
    /// pc.cpp:3072-3078), which also ends a taxi call (ChangeState's vfunc_5).
    /// For MyPC the client then refreshes the game menu's portrait copy (FUN_141bd3620 is the PortraitPC, CreatePortraitPC
    /// portraitpc.cpp:120; its vfunc_149 @0x141699d60, :145-174, re-copies the source pc's shown equips and gems,
    /// scenestategame.cpp:7846-7851): <see cref="OwnLookChanged"/>, which <see cref="Ms2Godot.Ui.PortraitView"/> copies at its
    /// next frame.
    /// </summary>
    void OnSetCraftMode(SetCraftMode m)
    {
        if (m.Id != selfObject)
        {
            if (remote?.SetCraftMode(m.Id, m.CubeMode, m.CraftMode, m.Item) == true)
                if (LiveCheck) GD.Print($"live: SetCraftMode pc {m.Id} mode {m.CubeMode} craft {m.CraftMode}");
            return;
        }
        if (!Me.Dead && !CubeCraft.InCubeMode)
        {
            if (player != null && IsInstanceValid(player)) player.EnterIdleOrFall(!CubeCraft.ModelLoaded);
            EndTaxiCall();
        }
        CubeCraft.ConstructionUnlockOnEnter ??= ConstructionUnlockOnEnter;
        EnsureCubeLocks();
        if (CubeCraft.Set(m.CubeMode, m.CraftMode, m.Item, Me.Dead) is { } modeSound) FieldAudio.Instance?.PlayUi(modeSound);   // MyPC::vfunc_135
        BuildGuidesAfterMode(m.CubeMode, m.CraftMode);
        OwnLookChanged?.Invoke();   // the portrait PC's vfunc_149 (scenestategame.cpp:7846-7851)
        GD.Print($"live: SetCraftMode mode {m.CubeMode} craft {m.CraftMode} item {m.Item?.ItemId ?? 0}");
    }

    /// <summary>RebuildGuides' carried model (Unk_PCCubeCraft::FUN_1410a9630, cubecraft_2.cpp:467-531) for the own pc's
    /// craft, on the bound body (<see cref="Look.CarriedModel"/>), and the body's carry stance (<see cref="Player.Craft"/>).</summary>
    void SyncCarriedModel()
    {
        if (player == null || !IsInstanceValid(player)) return;
        bool on = Look.CarriedModel.Sync(player.Visual, CubeCraft.Current, fieldBuilder, Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), ItemDataOf, GuideModels);
        // the move states' cube tests: IsInCubeMode, IsCubeMode1, FUN_141659690 (a held lift) and HasGuide2
        player.Craft = new Player.CraftStance
        {
            InCubeMode = CubeCraft.InCubeMode, CubeMode1 = CubeCraft.CubeMode == 1, HoldsLift = CubeCraft.Current is { HoldsLift: true }, HasGuide2 = on,
        };
        if (on || CubeCraft.Current?.CarriesItemModel == true) GD.Print($"live: carried model of item {CubeCraft.Current?.Item?.ItemId ?? 0}: {(on ? "on the body" : "not built")}");
        // the craft's gear (Unk_PCCubeCraft::FUN_1410ad780 / FUN_1410add30, cubecraft_2.cpp:807-865): put on or taken off
        var gear = CraftGearOf(CubeCraft);
        if (ownGear.Set(gear))
        {
            RedressOwn();
            GD.Print($"live: craft gear {(gear.Count == 0 ? "off" : string.Join(" ", gear.Select(g => g.Id)))}");
        }
        RefreshLiftMarkers();
    }

    /// <summary>The gear the own pc's craft wears (<see cref="Ms2.Ui.CraftGear"/>), as last dressed on the bound body.</summary>
    readonly Ms2.Ui.CraftGear.Dressed ownGear = new();
    // read once; a flag beside the struct, not a Nullable of it (a value type's Nullable is compiled when first called)
    static Ms2.Ui.CraftGear.Ids craftGearIds;
    static bool craftGearIdsRead;
    static readonly System.Func<int, bool> craftGearItemExists = id => ItemDataOf(id) != null;
    /// <summary>A pc's craft gear: the constants' item ids, the item data as FUN_140523c40's test.</summary>
    internal static IReadOnlyList<EquipItem> CraftGearOf(Ms2.Ui.CubeCraftState cube)
    {
        if (!craftGearIdsRead) { craftGearIds = Ms2.Ui.CraftGear.Ids.From(Constants()); craftGearIdsRead = true; }
        return Ms2.Ui.CraftGear.Of(cube, craftGearIds, craftGearItemExists);
    }

    /// <summary>WorldService::FUN_141bd3920 (worldservice_1.cpp:7117-7131) at the end of a craft start or stop
    /// (cubecraft_2.cpp:416), the own pc's or another's: each lift target box's and target guide's marker by the own pc's cube mode and craft
    /// item (<see cref="Ms2.Ui.LiftableTargetBoxes.RefreshMarkers"/>).</summary>
    internal void RefreshLiftMarkers()
    {
        if (LiftTargets.Count == 0 && LiftTargets.Guides.Count == 0) return;
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        LiftTargets.RefreshMarkers(CubeCraft.InCubeMode, CubeCraft.Current?.Item?.ItemId ?? 0, Quests.All,
            id => World.NpcTalk.ClientQuests(packs).Quest(id));
    }

    /// <summary>ResponseCube modes 0 and 1 (scenestategame.cpp:9885-9915): the pc by id, and only a pc in the cube mode with a craft
    /// (Unk_PCCubeCraft::SetMode / SetCurrentItem, cubecraft_2.cpp:693-723: <see cref="Ms2.Ui.CubeCraftState.SetCraftMode"/> /
    /// <see cref="Ms2.Ui.CubeCraftState.SetCraftItem"/>, which rebuild the craft's guides and, for the local pc, select the cube
    /// in the open palette through <see cref="Ms2.Ui.CubeCraftState.CurrentItemSelected"/>). Another pc's go to
    /// <see cref="RemoteLayer.SetCraftModeAnswer"/> / <see cref="RemoteLayer.SetCraftItemAnswer"/>.
    /// </summary>
    void OnResponseCubeCraft(ResponseCubeCraft m)
    {
        if (m == null) return;
        if (m.PcId != selfObject)
        {
            bool took = m.Mode == ResponseCubeCraft.ModeSetMode ? remote?.SetCraftModeAnswer(m.PcId, m.CraftMode) == true : remote?.SetCraftItemAnswer(m.PcId, m.Item) == true;
            if (took && LiveCheck) GD.Print($"live: ResponseCube 0x{m.Mode:x} pc {m.PcId}");
            return;
        }
        if (!CubeCraft.InCubeMode || CubeCraft.Current == null) return;
        if (m.Mode == ResponseCubeCraft.ModeSetMode) CubeCraft.SetCraftMode(m.CraftMode);
        else CubeCraft.SetCraftItem(m.Item);
        GD.Print($"live: ResponseCube 0x{m.Mode:x} craft {CubeCraft.Current?.Mode} item {CubeCraft.Current?.Item?.ItemId ?? 0}");
    }

    /// <summary>CSceneStateGame::OnGuideObject (scenestategame.cpp:12256-12366) for the construction guides (type 0).
    /// Create (mode 0) and remove (mode 1) need the owner pc, found by its character id (WorldService::FUN_141bd1530 compares
    /// PCBase::FUN_141656a80, the character id, worldservice_1.cpp:6211-6227, pc.cpp:1489), or the packet is dropped (:12268, :12322); the own guide is
    /// <see cref="Ms2.Ui.CubeCraftState.CreateGuide"/> (position = the owner's point + 50 in z, the packet's direction) and
    /// <see cref="Ms2.Ui.CubeCraftState.RemoveGuide"/>: a removed guide of the own pc with an active craft sends SendCraftModeOff
    /// and shows common text 0xbb2 (:12326-12333). Sync (mode 2) moves the guide to the record's point
    /// (<see cref="Ms2.Ui.CubeCraftState.ApplyGuideSync"/>).
    /// Another pc's construction guide is that pc's guide (<see cref="RemoteLayer.OnConstructionGuideCreate"/>,
    /// <see cref="RemoteLayer.OnConstructionGuideRemove"/>); a sync the own craft does not hold goes to the guide with that
    /// id whoever owns it (FindObjectById, :12341-12350, <see cref="RemoteLayer.OnConstructionGuideSync"/>).
    /// The skill magic guides (type 2, every mode) go to <see cref="OnMagicGuideObject"/> first; fishing guides (type 1,
    /// local and remote PCs) go to <see cref="OnFishingGuide"/>.
    /// The own guide's flight is <see cref="Ms2.Ui.CubeCraftState.FloatStep"/>, its records <see cref="SendOwnGuideSync"/>, the
    /// camera on it <see cref="FocusOwnGuideCamera"/>.
    /// Mode 3 (release, :12352-12365) is only the skill magic guide's (PC::GetSkillMagicControlGuide, then ReleaseGuide), handled by
    /// <see cref="OnMagicGuideObject"/>; the construction guide's model (60100001, cubecraft_1.cpp:546-548) is
    /// <see cref="Ms2Godot.World.ConstructionGuideActors"/>.</summary>
    void OnGuideObject(GuideObjectMessage m)
    {
        if (OnMagicGuideObject(m) || OnFishingGuide(m)) return;
        switch (m)
        {
            case GuideObjectMessage.Create c:
                if (c.Type != GuideObjectMessage.TypeConstruction) return;
                if (c.OwnerUid != CharacterId)
                {
                    // the owner pc is another player (FUN_141bd1530 finds any pc, :12268-12274)
                    if (remote?.OnConstructionGuideCreate(c.OwnerUid, c.GuideId, new System.Numerics.Vector3(c.Direction.X, c.Direction.Y, c.Direction.Z), c.ItemId) == true && LiveCheck)
                        GD.Print($"live: GuideObject create {c.GuideId} of {c.OwnerUid}");
                    return;
                }
                if (player == null || !IsInstanceValid(player)) return;
                CubeCraft.CreateGuide(c.GuideId, c.OwnerUid, CubeCraft.Owner.Point,
                    new System.Numerics.Vector3(c.Direction.X, c.Direction.Y, c.Direction.Z), c.ItemId);
                GD.Print($"live: GuideObject create {c.GuideId} item {c.ItemId}");
                break;
            case GuideObjectMessage.Remove rm:
                if (rm.OwnerUid != CharacterId)
                {
                    // another pc's guide goes; no craft of the local pc ends (:12334 tests the local pc)
                    if (remote?.OnConstructionGuideRemove(rm.OwnerUid, rm.GuideId) == true && LiveCheck) GD.Print($"live: GuideObject remove {rm.GuideId} of {rm.OwnerUid}");
                    return;
                }
                if (rm.GuideId == OwnGuideId) DropOwnGuideBuffs();   // the guide's list goes with it (PCBase::vfunc_15's ClearAll, pcbase.cpp:873)
                var removal = CubeCraft.RemoveGuide(rm.GuideId, true, Me.Dead);
                GD.Print($"live: GuideObject remove {rm.GuideId}: {removal}");
                if (removal == Ms2.Ui.CubeCraftState.GuideRemoval.SendCraftModeOff) EndCraftForRemovedGuide();
                break;
            case GuideObjectMessage.Sync sy:
                if (CubeCraft.ApplyGuideSync(sy.GuideId, sy.Records)) { if (LiveCheck) GD.Print($"live: GuideObject sync {sy.GuideId}"); }
                else if (remote?.OnConstructionGuideSync(sy.GuideId, sy.Records) == true && LiveCheck && sy.Records.Count > 0)
                    GD.Print($"live: remote GuideObject sync {sy.GuideId}: {sy.Records.Count} record(s), last at ({sy.Records[^1].Position.X},{sy.Records[^1].Position.Y},{sy.Records[^1].Position.Z}) move 0x{sy.Records[^1].Animation:x2}");
                break;
        }
    }

    /// <summary>OnGuideObject mode 1's end for a removed guide of the local pc with an active craft, any guide type
    /// (scenestategame.cpp:12334-12338, <see cref="Ms2.Ui.CubeCraftState.GuideRemovedEndsCraft"/>): MyPC::SendCraftModeOff and
    /// common text 0xbb2.</summary>
    void EndCraftForRemovedGuide()
    {
        SendCraftModeOff();
        string text = MessageBoxData.Common(Ms2.Ui.CubeCraftState.GuideEndedText);
        if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
    }

    /// <summary>CSceneStateGame::OnResponseCube (scenestategame.cpp:9876), the held-item modes (<see cref="HeldItem.ResponseCube"/>)
    /// and their errors' build notice for the local pc (<see cref="BuildNotice.OfHeldItemResponse"/>); another pc's go to
    /// <see cref="RemoteLayer.ResponseCube"/>.
    /// The housing modes 0x27 / 0x35 / 0x37 fill <see cref="Housing"/>. The place answers 0xa / 0xf add their cube to the
    /// player's cube map (<see cref="Ms2.Ui.CubeCellMap.Apply"/>).
    /// The place answers' own-pc part (the guide, the place sound and an error's notice) is
    /// <see cref="Ms2.Ui.CubeCraftState.OnPlaceAnswer"/>, before the cube goes into the map as in the client.
    /// The remove answer 0xc takes its cube out of the player's cube map (<see cref="Ms2.Ui.CubeCellMap.Apply(ResponseCubeRemove)"/>)
    /// after its own-pc part (<see cref="Ms2.Ui.CubeCraftState.OnRemoveAnswer"/>: the guide shown, the remove sound).
    /// The rotate answer 0xe turns its cube (scenestategame.cpp:10073-10091, <see cref="Ms2.Ui.CubeCellMap.Apply(ResponseCubeRotate)"/>);
    /// the resize answers 0x25 / 0x26 / 0x2c / 0x2d / 0x3e set the area or height and run the area rule when a value changed
    /// (:10411-10550, <see cref="Ms2.Ui.CubeCellMap.Apply(ResponseCubeResize)"/>). The field's runtime cube layer
    /// (world/FieldCubes) draws and collides what these changes leave in the cube map.
    /// The home info mode 0x14 fills <see cref="Home"/>; the row modes 0x2a / 0x2b fill <see cref="HomeRows"/>.
    /// The home info dialog's modes 0x15 / 0x1d / 0x19 / 0x1c / 0x38 / 0x39 / 0x3a / 0x3b fill the cube map service and raise
    /// <see cref="HomeInfoRefreshed"/>.
    /// Mode 0x11 looks the answer's cube key up in the field's cube map (IsWeaponCube); 0x11 and 0x12 go to the own or a remote
    /// pc's held item, and a 0x11 hold sends the weapon cube away until its tick (CubeCellMap.SendAway), as 0x1b does for each
    /// cube it lists.
    /// Modes 9 / 0x18 / 0x28 / 0x29 show their error's build notice; 0x16 is the plot sale state (<see cref="Ms2.Ui.CubePlots.SetSaleState"/>);
    /// 0x1a is the visitor kick-out box (<see cref="Ms2.Ui.HomeReturn.KickOutBox"/>); 0x3d the decorating exp notice; 0x47 the home
    /// summon's system notice.
    /// Modes 0x20 / 0x21 hold and release the item notices of a bulk build (<see cref="CubeNotices"/>, MyPC m_n15e4); 0x20 also
    /// closes the inventory dialog (CloseDialog(0x4e2d)).
    /// STILL-OPEN: mode 0x45 (SendRequestCubeMode68), which neither server sends.</summary>
    void OnResponseCube(Ms2.Net.Wire.RawPacket p)
    {
        var r = p.Reader();
        byte mode = r.ReadByte();
        switch (mode)
        {
            case ResponseCubeCraft.ModeSetMode:
            case ResponseCubeCraft.ModeSetItem: OnResponseCubeCraft(ResponseCubeCraft.Read(p.Reader())); return;
            case CubeNoticeHold.ModeHold:
            case CubeNoticeHold.ModeRelease:
                if (CubeNotices.Apply(mode, player != null && IsInstanceValid(player))) InteractUiDialogClose?.Invoke(Ms2.Ui.Hud.InventoryController.UiId);
                if (LiveCheck) GD.Print($"live: ResponseCube 0x{mode:x}: item notices held {CubeNotices.Held}");
                return;
            case ResponseCubeHousingGrade.Mode:
                if (ResponseCubeHousingGrade.Read(r, accountId) is { Mine: true } grade) { Housing.Apply(grade); HousingGradeChanged?.Invoke(); }
                return;
            case ResponseCubeHouseOwner.Mode: OnHouseOwner(ResponseCubeHouseOwner.Read(r)); return;
            case ResponseCubeErrorOnly.ModeExtendPlot:
            case ResponseCubeErrorOnly.ModePasscode:
            case ResponseCubeErrorOnly.ModeCheckIn:
            case ResponseCubeErrorOnly.ModeGradeReward:
                if (ResponseCubeErrorOnly.Read(r, mode).Error is var error and not 0) ShowBuildNotice(error);
                return;
            case ResponseCubeSaleState.Mode:
            {
                var sale = ResponseCubeSaleState.Read(r);
                FieldCubeCells()?.Plots.SetSaleState(sale.Plot, sale.Block, sale.State, sale.Value);
                return;
            }
            case ResponseCubeKickOut.Mode:
                if (player != null && IsInstanceValid(player))
                {
                    if (LiveCheck) GD.Print("live: ResponseCube 0x1a: kicked out box");
                    Ms2.Ui.Hud.MessageBoxQueue.Show(Ms2.Ui.HomeReturn.KickOutBox(MessageBoxData.Common(ResponseCubeKickOut.Text),
                        () => SendTalk(new RequestMoveFieldLeave())));
                }
                return;
            case ResponseCubeConstructExp.Mode:
                if (ResponseCubeConstructExp.Read(r).Shows(CubeMap.ConstructExpNoticeArmed))
                {
                    ShowBuildNotice(ResponseCubeConstructExp.OverTime);
                    CubeMap.ConstructExpNoticeArmed = false;
                }
                return;
            case ResponseCubeSummonError.Mode:
                if (ResponseCubeSummonError.Read(r).Notice is var summonNotice and not 0) SystemNoticeSink?.Invoke(MessageBoxData.Common(summonNotice));
                return;
            case ResponseCubeHomeName.Mode: OnHomeName(ResponseCubeHomeName.Read(r)); return;
            case ResponseCubeHomeMessage.Mode: OnHomeMessage(ResponseCubeHomeMessage.Read(r)); return;
            case ResponseCubeHomeVote.Mode: OnHomeVote(ResponseCubeHomeVote.Read(r)); return;
            case ResponseCubeHomeScore.Mode: OnHomeScore(ResponseCubeHomeScore.Read(r)); return;
            case ResponseCubeReturnMap.Mode: if (player != null && IsInstanceValid(player)) HomeReturnMap = ResponseCubeReturnMap.Read(r).MapId; return;
            case ResponseCubeHomeBudget.Mode: OnHomeBudget(ResponseCubeHomeBudget.Read(r)); return;
            case ResponseCubeHomeHelper.ModeAdd:
            case ResponseCubeHomeHelper.ModeRemove: OnHomeHelper(ResponseCubeHomeHelper.Read(r, mode)); return;
            case ResponseCubeHomeHelpers.Mode: OnHomeHelpers(ResponseCubeHomeHelpers.Read(r)); return;
            case ResponseCubeOwnerTrophies.Mode: Housing.Apply(ResponseCubeOwnerTrophies.Read(r)); return;
            case ResponseCubeSecondOwner.Mode: Housing.Apply(ResponseCubeSecondOwner.Read(r), accountId); return;
            case ResponseCubePlace.ModePlace:
            case ResponseCubePlace.ModeReplace:
            {
                var placed = ResponseCubePlace.Read(p.Reader());
                switch (CubeCraft.OnPlaceAnswer(placed, selfObject, Me.Dead))
                {
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.Placed: FieldAudio.Instance?.PlayUi(Ms2.Ui.CubeCraftState.PlaceSound); break;
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.SameItemHeld: ShowSameItemHeld(); break;
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.BuildNotice: ShowBuildNotice(placed.Error); break;
                }
                Func<int, bool> exists = id => ItemExists?.Invoke(id) ?? true;
                // the cube service needs no local player: another builder's cube can come between the field's load and the own FieldAddUser
                var fieldCells = FieldCubeCells();
                // FUN_1410c4850 / FUN_1410c4e20 set the design changed flag after their CreateCube (cubemapinformationservice_3.cpp:2717-2772)
                bool design = fieldCells?.MarksDesignChanged(placed, exists, fieldEntry.TimerEnabled) ?? false;
                bool added = fieldCells?.Apply(placed, exists) ?? false;
                if (design) CubeMap.SetDesignChanged(true, OwnAccountId);
                if (LiveCheck) GD.Print($"live: ResponseCube 0x{placed.Mode:x} error {placed.Error} cell 0x{placed.Cell:x} item {placed.Item?.ItemId ?? 0}{(added ? ", cube added" : "")}{(design ? ", design changed" : "")}");
                if (added && selfObject != -1 && placed.CharacterId == selfObject) OwnCubesEdited?.Invoke();
                FieldCubesMade(added ? 1 : 0);   // CreateCube's cube waits for its entity too (f78, :2699)
                return;
            }
            case ResponseCubeRemove.Mode:
            {
                var removed = ResponseCubeRemove.Read(p.Reader());
                switch (CubeCraft.OnRemoveAnswer(removed, selfObject, Me.Dead))
                {
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.Removed: FieldAudio.Instance?.PlayUi(Ms2.Ui.CubeCraftState.RemoveSound); break;
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.SameItemHeld: ShowSameItemHeld(); break;
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.BuildNotice: ShowBuildNotice(removed.Error); break;
                }
                var fieldCells = FieldCubeCells();
                bool design = fieldCells?.MarksDesignChanged(removed, fieldEntry.TimerEnabled) ?? false;   // FUN_1410c4b50, :2733-2741
                bool gone = fieldCells?.Apply(removed) ?? false;
                if (design) CubeMap.SetDesignChanged(true, OwnAccountId);
                if (gone && selfObject != -1 && removed.CharacterId == selfObject) OwnCubesEdited?.Invoke();
                if (LiveCheck) GD.Print($"live: ResponseCube 0xc error {removed.Error} cell 0x{removed.Cell:x}{(gone ? ", cube removed" : "")}{(design ? ", design changed" : "")}");
                return;
            }
            case ResponseCubeRotate.Mode:
            {
                var turned = ResponseCubeRotate.Read(r);
                if (turned.Error == 0 && selfObject != -1 && turned.CharacterId == selfObject) FieldAudio.Instance?.PlayUi(Ms2.Ui.CubeCraftState.RotateSound);
                switch (CubeCraft.OnRotateError(turned, selfObject))
                {
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.SameItemHeld: ShowSameItemHeld(); break;
                    case Ms2.Ui.CubeCraftState.PlaceAnswer.BuildNotice: ShowBuildNotice(turned.Error); break;
                }
                bool done = FieldCubeCells()?.Apply(turned) ?? false;
                if (done && selfObject != -1 && turned.CharacterId == selfObject) OwnCubesEdited?.Invoke();
                if (LiveCheck) GD.Print($"live: ResponseCube 0xe error {turned.Error} cell 0x{turned.Cell:x} rotation {turned.Rotation}{(done ? ", cube turned" : "")}");
                return;
            }
            case ResponseCubeResize.ModeArea:
            case ResponseCubeResize.ModeAreaOther:
            case ResponseCubeResize.ModeHeight:
            case ResponseCubeResize.ModeHeightOther:
            case ResponseCubeResize.ModeBoth:
            {
                var resized = ResponseCubeResize.Read(r, mode);
                if (resized.Error != 0) { ShowBuildNotice(resized.Error); return; }
                bool ran = FieldCubeCells()?.Apply(resized) ?? false;
                if (ran) AreaRuleTail();
                if (LiveCheck) GD.Print($"live: ResponseCube 0x{mode:x} area {resized.Area} height {resized.Height}{(ran ? ", area rule ran" : "")}");
                HomeResized?.Invoke();
                return;
            }
            case ResponseCubePlotOwner.Mode:
            {
                var taken = ResponseCubePlotOwner.Read(r);
                if (taken.Error != 0) { ShowBuildNotice(taken.Error); return; }
                bool set = FieldCubeCells()?.Plots.SetOwner(taken.Plot, taken.Block, taken.Name, taken.OwnerId) ?? false;
                triggerFieldOf(this)?.SaleEffects?.OwnerChanged(taken.Plot, set);   // the sale effect after a new owner
                if (taken.OwnerId == accountId) Send(new HomeNameRequest(taken.Name));
                if (LiveCheck) GD.Print($"live: ResponseCube 2 plot {taken.Plot} block {taken.Block} owner {taken.OwnerId}{(set ? ", owner set" : "")}");
                return;
            }
            case ResponseCubePlotRelease.Mode:
            {
                var released = ResponseCubePlotRelease.Read(r);
                if (released.Error != 0) { ShowBuildNotice(released.Error); return; }
                // FUN_1410c44b0 (:2553-2580): the plot, its owner and its sale post (ff8) first; with the flag byte 0 the plot's
                // placed cubes clear (FUN_1410c2a90, scenestategame.cpp:9953); then the own marks hide before the owner goes,
                // the build cells rebuilt (FUN_1410cd440) and the sale effect
                var plotCells = FieldCubeCells();
                var field = triggerFieldOf(this);
                Func<int, bool> hasPost = plot => field?.SaleEffects?.Posts.Of(plot) != null;
                int cleared = 0;
                bool removed = plotCells != null && plotCells.Plots.RemoveOwner(released.Plot, released.Block, hasPost,
                    o => field?.PlotMarks?.Released(o, released.Plot, accountId),
                    released.Flag ? null : plot => cleared = plotCells.ClearPlotCubes(plot, hasPost));
                if (removed) RebuildBuildCells(plotCells);
                field?.SaleEffects?.OwnerChanged(released.Plot, removed);
                if (LiveCheck) GD.Print($"live: ResponseCube 5 plot {released.Plot} block {released.Block} flag {(released.Flag ? 1 : 0)}{(removed ? $", owner removed, {cleared} cubes cleared" : "")}");
                return;
            }
            case ResponseCubeBlueprintUpload.Mode:
            {
                var bp = ResponseCubeBlueprintUpload.Read(r);
                GD.Print($"live: ResponseCube 0x3f ok={bp.Ok} item={bp.ItemUid} bp={bp.BlueprintUid}");
                BlueprintUploadCreated?.Invoke(bp);
                return;
            }
            case ResponseCubeContract.Mode:
                // scenestategame.cpp:9936-9944: only with a local player
                if (player == null || !IsInstanceValid(player)) return;
                HomeContracted?.Invoke();
                FieldAudio.Instance?.PlayUi(ResponseCubeContract.LandSound);
                FieldAudio.Instance?.PlayUi(ResponseCubeContract.HouseSound);
                // scenestategame.cpp:9942: FUN_141275260(0x6f1, 3, 1)
                EmitSystemNotice(MessageBoxData.Common(ResponseCubeContract.Notice), Ms2.Ui.Hud.SystemTextController.Info);
                if (LiveCheck) GD.Print("live: ResponseCube 4 contract made");
                return;
            case ResponseCubeForfeit.Mode:
            {
                var given = ResponseCubeForfeit.Read(r);
                // scenestategame.cpp:9966, :9968: FUN_141275260(0x6c1 / 0x6f2, 3, 1)
                EmitSystemNotice(MessageBoxData.Common(given.Notice), Ms2.Ui.Hud.SystemTextController.Info);
                // scenestategame.cpp:9968-9975: the ugc event and the sound only with a local player
                if (player != null && IsInstanceValid(player))
                {
                    HomeForfeited?.Invoke();
                    if (game.Profile.IsGms2)
                    {
                        var (constant, own) = given.ReturnHomeSkill;
                        Cooltimes.ClearSkill((uint)(Constants()?.Int(constant, own) ?? own));
                    }
                    FieldAudio.Instance?.PlayUi(ResponseCubeForfeit.Sound);
                }
                if (LiveCheck) GD.Print($"live: ResponseCube 7 home given up reason 0x{given.Reason:x} map {given.Map} plot {given.Plot}");
                return;
            }
            case ResponseCubeHomeInfo.Mode: OnHomeInfo(ResponseCubeHomeInfo.Read(r, game.Profile)); return;
            case ResponseCubeRowSwitch.Mode: HomeRows.Apply(ResponseCubeRowSwitch.Read(r)); return;
            case ResponseCubeSelectUid.Mode: PaletteSelectUid?.Invoke(ResponseCubeSelectUid.Read(r).Uid); return;   // :10699-10706
            case ResponseCubeRowLevel.Mode: HomeRows.Apply(ResponseCubeRowLevel.Read(r)); return;
            case ResponseCubeSaveSlot.ModeDesign:
            case ResponseCubeSaveSlot.ModeBlueprint: OnSaveSlot(ResponseCubeSaveSlot.Read(r, mode)); return;
            case ResponseCubeHomeOption.ModeBackground:
            case ResponseCubeHomeOption.ModeLight:
            case ResponseCubeHomeOption.ModeCamera: OnHomeOption(ResponseCubeHomeOption.Read(r, mode)); return;
            case ResponseCubeBill.ModeCube: Bill.OnBill(ResponseCubeBill.Read(r, ResponseCubeBill.ModeCube)); return;
            case ResponseCubeBill.ModeBlueprint: Bill.OnBill(ResponseCubeBill.Read(r, ResponseCubeBill.ModeBlueprint)); return;
        }
        if (mode == ResponseCubeAwayCubes.Mode)
        {
            // :10195-10206: each listed cube GetCubeByKey finds goes away until its tick
            var listed = ResponseCubeAwayCubes.Read(p.Reader());
            var away = FieldCubeCells();
            if (listed == null || away == null) return;
            int tick = game.Session.ServerTick;
            foreach (var (key, respawn) in listed.Cubes) away.SendAway(key, respawn, tick);
            if (LiveCheck) GD.Print($"live: ResponseCube 0x1b {listed.Cubes.Count} cube(s) away");
            return;
        }
        var m = ResponseCubeHeldItem.Read(p.Reader());
        if (m == null) return;
        // the pc by id (:10165 / :10180): another pc's held item is its own; the cube weapon test is the map's cube at the key
        var cells = FieldCubeCells();
        Func<int, bool> weaponAt = key => cells?.IsWeaponCube(key) ?? false;
        if (m.Id == selfObject) HeldItem.ResponseCube(m, selfObject, weaponAt, ItemExists?.Invoke(m.ItemId) ?? true);
        else remote?.ResponseCube(m, weaponAt);
        // :10153-10158: the weapon cube goes away until the answer's tick for any pc's hold (the client does it before the pc
        // lookup; here after the hold, whose cube lookup an away cube would miss)
        cells?.AwayOnHold(m, game.Session.ServerTick);
        int notice = BuildNotice.OfHeldItemResponse(m, selfObject);
        if (notice != 0) ShowBuildNotice(notice);
        if (LiveCheck) GD.Print($"live: ResponseCube 0x{m.Mode:x} error {m.Error} id {m.Id}");
    }

    /// <summary>LoadCubes (RecvOp 0x6A), CSceneStateGame::OnLoadCubes (@0x141728110, scenestategame.cpp:10857): mode 0's
    /// house cubes go into the field's cube map through the 0xa place path (<see cref="Ms2.Ui.CubeCellMap.Load"/>); the cubes
    /// made may answer the field entry (<see cref="FieldCubesMade"/>). Modes 1-3 (:10902-10944) fill the plot states, owners
    /// and sale states (<see cref="Ms2.Ui.CubePlots.Apply"/>). The cubes come before the own FieldAddUser, so they go to the
    /// built field's cube map, not through the bound player.</summary>
    void OnLoadCubes(Ms2.Net.Wire.RawPacket p)
    {
        var cells = FieldCubeCells();
        var m = LoadCubes.Read(p.Reader());
        if (m == null)
        {
            var plots = LoadCubesPlots.Read(p.Reader());
            if (plots != null && cells != null) cells.Plots.Apply(plots);
            return;
        }
        int added = cells?.Load(m, id => ItemExists?.Invoke(id) ?? true) ?? 0;
        GD.Print($"live: LoadCubes {m.Cubes.Count} cube(s), {added} added");
        FieldCubesMade(added);
    }

    /// <summary>ResponseCube 0x2e / 0x40 (scenestategame.cpp:10655-10697): an error shows its build notice; otherwise, for the own
    /// character with the service up, the slot goes into the list and the changed flag clears; then the open slot dialog updates.</summary>
    void OnSaveSlot(ResponseCubeSaveSlot m)
    {
        if (m.Error != 0) { ShowBuildNotice(m.Error); return; }
        // the client tests the service pointer (the home's CubeMapInformationService); here the field id stands for it
        if (m.CharacterId == accountId && FieldId != null)
        {
            if (m.Mode == ResponseCubeSaveSlot.ModeDesign) CubeMap.SetDesignSlot(m.CharacterId, m.Slot, m.Name, m.Time);
            else CubeMap.SetBlueprintSlot(m.CharacterId, m.Slot, m.Name, m.Time);
            CubeMap.SetDesignChanged(false, accountId);
        }
        SaveSlotsUpdated?.Invoke();
    }

    /// <summary>ResponseCube 0x33 / 0x34 / 0x36 (scenestategame.cpp:10699-10743): an error shows its build notice; otherwise the home
    /// setting's byte is set and its own apply runs (:10714 ApplyBg, :10727 ApplyLight, :10740 ApplyCamera, ugchomebgdata.cpp:166-172).</summary>
    void OnHomeOption(ResponseCubeHomeOption m)
    {
        if (m.Error != 0) { ShowBuildNotice(m.Error); return; }
        if (m.Mode == ResponseCubeHomeOption.ModeBackground) { CubeMap.SetBackground(m.Value); ApplyHomeSetting(m.Value, null, null); }
        else if (m.Mode == ResponseCubeHomeOption.ModeLight) { CubeMap.SetLighting(m.Value); ApplyHomeSetting(null, m.Value, null); }
        else { CubeMap.SetCamera(m.Value); ApplyHomeSetting(null, null, m.Value); }
    }

    /// <summary>UgcHomeOptionData's rows, by the document position the setting bytes key (the option dialog's data).</summary>
    public Func<Ms2.Formats.World.UgcHomeOptionData> HomeOptions;

    /// <summary>The home settings that came before the field was built (the LoadUgcMap's house info); they run when it is built.</summary>
    (byte? Bg, byte? Light, byte? Camera)? pendingHomeSetting;

    /// <summary>
    /// Unk_UhSetting::Apply (@0x140b68f60, ugchomebgdata.cpp:274-279) runs the three, an option packet runs its own: ApplyBg swaps the
    /// backdrop (<see cref="Field.ChangeBackground"/>), ApplyLight sets the ambient colour (<see cref="Ms2.Ui.Hud.IFieldLights.Ambient"/>),
    /// ApplyCamera enters the home camera mode (<see cref="Field.ApplyHomeCamera"/>). Before the field is built they wait for it.
    /// </summary>
    void ApplyHomeSetting(byte? bg, byte? light, byte? camera)
    {
        if (triggerField == null || !GodotObject.IsInstanceValid(triggerField)) { pendingHomeSetting = Ms2.Net.HomeSettingParts.Merge(pendingHomeSetting, bg, light, camera); return; }
        var data = HomeOptions?.Invoke();
        if (data == null) return;
        if (bg is byte b) ShowBackground(triggerField, data.GetBgPath(b));
        if (light is byte l)
        {
            var (r, g, bl) = data.GetLightColor(l);
            ((Ms2.Ui.Hud.IFieldLights)triggerField).Ambient = new System.Numerics.Vector3(r, g, bl);
        }
        if (camera is byte c)
        {
            var (ox, oy, oz) = data.GetCameraOffset(c);
            var (ux, uy, uz) = data.GetCameraUp(c);
            CameraUp = new System.Numerics.Vector3(ux, uy, uz);
            triggerField.ApplyHomeCamera(new System.Numerics.Vector3(ox, oy, oz), new System.Numerics.Vector3(ux, uy, uz));
        }
    }

    /// <summary>
    /// CameraMgr's m_d4 (ctor camera.cpp:753, ZERO): the camera up axis UgcHomeOptionData::ApplyCamera last set (ugchomebgdata.cpp:166-172).
    /// The manager is a singleton, so it outlives the field; other players' move axes read it (PCBase::vfunc_67, pcbase.cpp:1335-1339).
    /// </summary>
    public System.Numerics.Vector3 CameraUp { get; private set; }

    /// <summary>The camera mode the field runs (CameraMgr::GetModeType), 0 without a field.</summary>
    public int CameraModeId => triggerField != null && GodotObject.IsInstanceValid(triggerField) ? triggerField.CameraModeId : 0;

    /// <summary>
    /// UIHomeMenuDialog::SetFreeCamera's camera work (uihomemenudialog.cpp:668-684): on, CameraMgr::SetPendingMode(6); off, the mode is
    /// left and ApplyCamera runs with the cube map's camera byte (<see cref="Ms2.Net.CubeMapInfo.Camera"/>), which enters the home camera.
    /// </summary>
    public void SetFreeCamera(bool on)
    {
        if (triggerField == null || !GodotObject.IsInstanceValid(triggerField)) return;
        triggerField.SetFreeCamera(on);
        if (!on) ApplyHomeSetting(null, null, CubeMap.Camera);
    }

    /// <summary>
    /// UIPhotoStudioMenuDialog::SetFreeCamera (@0x140e76270, uiphotostudiomenudialog.cpp:99-112):
    /// on enters free camera (mode 6); off returns to follow mode (2) without ApplyHomeCamera.
    /// </summary>
    public void SetPhotoStudioFreeCamera(bool on)
    {
        if (triggerField == null || !GodotObject.IsInstanceValid(triggerField)) return;
        if (on) triggerField.SetFreeCamera(true);
        else triggerField.ResetTriggerCamera(0f);
    }

    /// <summary>The built field's cube map (its player's CubeGrid), or null before the field is built.</summary>
    /// <summary>
    /// FunctionCube (CSceneStateGame::OnFunctionCube @0x1417212a0, scenestategame.cpp:3660 → CFunctionCubeService::FUN_14122f270
    /// @0x14122f270, functioncubeobject.cpp:2411): the state records switch the field's function cubes
    /// (<see cref="Ms2.Ui.FunctionCubes.Apply(Ms2.Net.Packets.FunctionCubeReply, long, bool, bool)"/>); a nurturing cube's record is
    /// read with its pet fields by the cube's kind. A use reply asks for a dialog, the furniture or a web link. KMS 0x0B, 0x0C and
    /// 0x0E (:2554-2578) of the own pc's nest carry its daily records (MyPC::ReadDailyRecords, <see cref="NurturingRecords"/>);
    /// 0x0B and 0x0C then run FUN_14122c460 (the pet's bar, and 0x0B's eat or play notice).
    /// The sub-kinds' dialogs, the trigger editor (sub-kind 1, <see cref="TriggerEditor"/>) and the furniture state 0x29 go through
    /// <see cref="OnFunctionCubeUse"/>. The home-made
    /// results (9, 10: :2492-2553) go to the cube's harvest time and <see cref="OnHomemadeResult"/>. 0x0D (:2581-2597) of the own pc shows the nest's error
    /// notice once per approach (<see cref="Ms2.Ui.FunctionCubes.NurtureError"/>); the use check FUN_14122bda0, which also
    /// handles m_bNotice, is <see cref="Ms2.Ui.FunctionCubes.CanUseNurturing"/>.
    /// </summary>
    void OnFunctionCube(Ms2.Net.Wire.RawPacket p)
    {
        var cubes = FieldCubeCells()?.Functions;
        // :2557-2560: no local player reads nothing past the mode; otherwise the owner and the nest decide (OwnNurture)
        var m = Ms2.Net.Packets.FunctionCubeReply.Read(p.Reader(), game.Profile, cubes == null ? null : cubes.IsNurturing,
            cubes == null ? noCubeKnown : cubes.Has, (owner, id) => OwnPlayer != null && Ms2.Ui.FunctionCubes.OwnNurture(cubes, owner, id, CharacterId));
        if (cubes == null) { ReadNotApplied("FunctionCube", m.Mode); return; }
        var r = cubes.Apply(m, CharacterId, OwnPlayer != null, OwnCurStateIdNow == Ms2.Ui.UseFurnitureState.StateId);
        switch (m.Kind)
        {
            case Ms2.Net.Packets.FunctionCubeKind.States:
            case Ms2.Net.Packets.FunctionCubeKind.State:
                if (LiveCheck)
                    foreach (var s in m.States)
                        GD.Print(cubes.Find(s.Id) is { } c
                            ? $"live: function cube {s.Id} state {s.State}{(s.Flag ? " moving" : "")}: now {c.State}, kind {c.Kind}, sequence '{c.Sequence}', sound '{c.Sound}'"
                            : $"live: function cube {s.Id} state {s.State}: {(cubes.FindPending(s.Id) != null ? "pending" : "no cube")}");
                return;
            case Ms2.Net.Packets.FunctionCubeKind.Use:
                if (LiveCheck) GD.Print($"live: function cube use {m.CubeId} owner {m.Owner}{(m.Owner == CharacterId ? " (own)" : "")} flag {m.Flag}: {r.Action}{(r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog ? $" {r.Dialog}" : "")}{(r.Cube != null ? $", state {r.Cube.State}" : ", no cube")}");
                TriggerEditor.OnUse(m, r, CharacterId, cubes);
                if (LiveCheck && r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog && r.Dialog == Ms2.Ui.TriggerEditor.DialogSubKind)
                    GD.Print($"live: trigger editor {(TriggerEditor.IsOpen ? "open on " + TriggerEditor.CubeId : "closed")}");
                if (r.Action != Ms2.Ui.FunctionCubes.UseAction.None) OnFunctionCubeUse(r);
                return;
            case Ms2.Net.Packets.FunctionCubeKind.LifeSkillSuccess:
            case Ms2.Net.Packets.FunctionCubeKind.LifeSkillFail:
            {
                bool ok = r.Action == Ms2.Ui.FunctionCubes.UseAction.HomemadeSuccess;
                if (LiveCheck) GD.Print($"live: function cube homemade {(ok ? "success" : "fail")} {m.CubeId} owner {m.Owner}{(m.Owner == CharacterId ? " (own)" : "")} count {m.Count}");
                if (r.Action is Ms2.Ui.FunctionCubes.UseAction.HomemadeSuccess or Ms2.Ui.FunctionCubes.UseAction.HomemadeFail)
                    OnHomemadeResult(r.Cube, ok, r.Count);
                return;
            }
            case Ms2.Net.Packets.FunctionCubeKind.NurtureDone:
            case Ms2.Net.Packets.FunctionCubeKind.NurtureUpdate:
            case Ms2.Net.Packets.FunctionCubeKind.NurtureRecords:
                OnNurtureRecords(cubes, m);
                return;
            case Ms2.Net.Packets.FunctionCubeKind.NurtureError:
            {
                // :2584-2589: the own pc's character id against the owner, then the nest of the id → ShowErrorNotice
                string text = OwnPlayer != null && m.Owner == CharacterId ? ShowNurtureNotice(cubes.NurtureError(m.CubeId, m.Error)) : null;
                if (LiveCheck) GD.Print($"live: function cube nurture error {m.Error} {m.CubeId} owner {m.Owner}{(m.Owner == CharacterId ? " (own)" : "")}: {(text != null ? $"notice '{text}'" : "no notice")}");
                return;
            }
            default:
                ReadNotApplied("FunctionCube", m.Mode);
                return;
        }
    }

    /// <summary>MyPC's daily nurturing records (m_n1648, m_list1650 the nests fed, m_list1680 the nests played with), from the
    /// last FunctionCube 0x0B/0x0C/0x0E of the own pc's nest; null before one.</summary>
    public Ms2.Net.Packets.FunctionCubeDailyRecords NurturingRecords { get; private set; }

    /// <summary>FUN_14122f270 cases 0xb, 0xc, 0xe: ReadDailyRecords, then FUN_14122c460(0) for 0xb and (1) for 0xc; the notice
    /// goes through ShowSystemNotice(text, 1, 1).</summary>
    void OnNurtureRecords(Ms2.Ui.FunctionCubes cubes, Ms2.Net.Packets.FunctionCubeReply m)
    {
        if (m.Records is not { } rec) { ReadNotApplied("FunctionCube", m.Mode); return; }
        NurturingRecords = rec;
        Ms2.Ui.FunctionCubes.NurtureNotice? n = null;
        if (m.Kind != Ms2.Net.Packets.FunctionCubeKind.NurtureRecords)
        {
            var k = Constants();
            n = cubes.NurtureDone(m.CubeId, m.Kind == Ms2.Net.Packets.FunctionCubeKind.NurtureDone ? 0 : 1,
                CubeMap.Owner == OwnAccountId, rec.Eaten.Count, rec.Played.Count,
                (uint) (k?.Int("NurturingEatMaxCount", 6) ?? 6), (uint) (k?.Int("NurturingPlayMaxCount", 2) ?? 2));
        }
        string text = ShowNurtureNotice(n);
        if (LiveCheck) GD.Print($"live: function cube nurture mode {m.Mode} {m.CubeId}: fed {rec.Eaten.Count} played {rec.Played.Count}{(text != null ? $", notice '{text}'" : "")}");
    }

    /// <summary>A nest notice's text (the common string, with the npc name and the counts when asked) through
    /// ShowSystemNotice(text, 1, 1); null when none.</summary>
    string ShowNurtureNotice(Ms2.Ui.FunctionCubes.NurtureNotice? n)
    {
        if (n is not { } notice || MessageBoxData.CommonByKey(notice.Key) is not { Length: > 0 } f) return null;
        string text = f;
        if (notice.Named)
        {
            string name = NpcTalk.NpcDisplayName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), notice.NpcId);
            text = notice.Counted ? Ms2.Quest.ClientFormat.Format(f, name, notice.Done, notice.Max) : Ms2.Quest.ClientFormat.Format(f, name);
        }
        SystemNoticeSink?.Invoke(text);
        return text;
    }

    /// <summary>The near constant of the nests' update (m_near, MasteryObjectInteractionDistance), read once.</summary>
    float? nestNear;

    /// <summary>FunctionCubeService::OnTick's nest part (CNurturingCubeObject::vfunc_3, <see cref="Ms2.Ui.FunctionCubes.TickNests"/>):
    /// only with the own pc in the field.</summary>
    void TickNests()
    {
        if (player == null || !IsInstanceValid(player) || FieldCubeCells()?.Functions is not { } cubes) return;
        nestNear ??= Constants()?.Float("MasteryObjectInteractionDistance", 300f) ?? 300f;
        var g = player.GlobalPosition;
        cubes.TickNests(new System.Numerics.Vector3(g.X, -g.Z, g.Y), nestNear.Value);   // FieldPortals.ToMs2
    }

    /// <summary>A bank cube's use reply asked for its store (OpenSubKindDialog case 4, OpenObjectStore); the HUD opens it.</summary>
    public event Action<Ms2.Ui.FunctionCubes.Cube> ObjectStoreRequested;

    /// <summary>A password cube's use reply (OpenSubKindDialog case 6, OpenHomePassword @0x1412282a0) with the cube's id; the HUD
    /// opens UIHomePasswordDialog.</summary>
    public event Action<string> HomePasswordRequested;
    /// <summary>The own player's place, remove or rotate of a cube was applied (the Design Lab console's unsaved-cubes flag: a script's cubes carry another actor).</summary>
    public event Action OwnCubesEdited;

    /// <summary>A cube of sub-kind 5 (BeautyMirror) asked for its sub scene (OpenSubKindDialog case 5, OpenCubeSubScene
    /// @0x141228200): the beauty shop scene with the cube's id.</summary>
    public event Action<string> CubeSubSceneRequested;

    /// <summary>A summon cube's use reply (OpenSubKindDialog case 7, OpenHomeSummon @0x141228340) with the cube's id; the HUD opens
    /// UIHomeSummonDialog.</summary>
    public event Action<string> HomeSummonRequested;

    /// <summary>A web-link cube's use reply (FUN_14122f270 mode 6, functioncubeobject.cpp:2459-2487): the cube to resolve via
    /// <see cref="Ms2.Ui.FunctionCubes.ResolveWebUrl"/>.</summary>
    public event Action<Ms2.Ui.FunctionCubes.Cube> FunctionCubeWebRequested;

    /// <summary>The FunctionCube sends of the object store window (its close, mode 7).</summary>
    public void SendFunctionCube(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }

    /// <summary>The furnishing storage's stacks by uid (item id), from OnFurnishingStorage (@0x141715bd0, scenestategame.cpp:2734-2815):
    /// 1 clears, 3 adds, 4 removes. The stacks are listed by the build palette's storage page: the same reply's item hub calls
    /// (vfunc_13 / 14 / 15 / 16, :2752-2794) are <see cref="Furnishing"/>'s events, the only listener of those calls.</summary>
    public readonly System.Collections.Generic.Dictionary<long, int> StoredFurnishing = new();

    /// <summary>The furnishing storage (DAT_143ab2e20) and the cube stock (OnFurnishingInventory) the build palette lists; its
    /// events are the item hub's calls the palette listens to.</summary>
    public readonly Ms2.Ui.Hud.FurnishingStock Furnishing = new();

    /// <summary>MyPC m_n15e4: OnResponseCube 0x20 / 0x21 hold the bag, storage and pet bag item notices of a bulk build.</summary>
    public readonly CubeNoticeHold CubeNotices = new();

    /// <summary>ResponseCube 0x32: the uid the palette selects (UIUGCCubePaletteDialog::SelectCubeByUid).</summary>
    public Action<long> PaletteSelectUid;

    /// <summary>The build palette's sends (RequestCube 0 / 1, the furnishing destroy).</summary>
    public void SendCubePalette(Ms2.Net.Wire.IOutPacket packet)
    {
        if (game != null) Send(packet);
    }

    void OnFurnishingStorage(Ms2.Net.Packets.FurnishingStorage m)
    {
        Furnishing.Apply(m);
        switch (m.Mode)
        {
            case 1: StoredFurnishing.Clear(); break;
            case 3: StoredFurnishing[m.Uid] = m.ItemId; break;
            case 4: StoredFurnishing.Remove(m.Uid); break;
        }
        if (LiveCheck) GD.Print($"live: FurnishingStorage mode {m.Mode} item {m.ItemId} uid {m.Uid}");
    }

    /// <summary>The destroy box's OK for a stored stack (UIUGCCubePaletteDialog::FUN_140eec330, uiugccubepalettedialog.cpp:1287-1298):
    /// FurnishingStorage 6 with its uid; the reply's mode 4 drops it. Returns whether the request went out (a scripted send); the palette
    /// whose OnDestroyCubeItem opens the box for its selected cube sends it through <see cref="SendCubePalette"/>.</summary>
    public bool SendFurnishingDestroy(long uid)
    {
        if (game == null || !StoredFurnishing.ContainsKey(uid)) return false;
        Send(new FurnishingDestroyRequest(uid));
        return true;
    }

    /// <summary>A scripted use of the nearest usable function cube within <paramref name="range"/> of the own pc: the request
    /// CFunctionCubeObject::vfunc_8 (@0x1412265d0, functioncubeobject.cpp:608-621) sends for it. Returns the cube, or null.</summary>
    public Ms2.Ui.FunctionCubes.Cube UseNearestFunctionCube(float range)
    {
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || OwnPlayer == null || game == null) return null;
        var g = OwnPlayer.GlobalPosition;
        var c = cubes.NearestUsable(new System.Numerics.Vector3(g.X, -g.Z, g.Y), range, OwnAccountId);
        if (c != null) Send(new FunctionCubeUseRequest(c.Id));
        return c;
    }

    Ms2.Ui.FunctionCubeActionState functionCubeAction;
    float? functionCubeDistance;
    float FunctionCubeDistance => functionCubeDistance ??=
        Constants()?.Float("FunctionCubeDistance", Ms2.Ui.FunctionCubes.DefaultActionRange) ?? Ms2.Ui.FunctionCubes.DefaultActionRange;

    /// <summary>FunctionCubeAction::vfunc_1 (@0x14095ae90, actionkeyobject.cpp:2031-2061): polls the nearest usable
    /// function cube within FunctionCubeDistance (135 by default). Zero allocations per poll.</summary>
    public bool PollFunctionCube(Ms2.Formats.Model.Vec3 playerMs2)
    {
        if (OwnPlayer == null) return false;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || cubes.Count == 0) return false;
        return functionCubeAction.Poll(cubes, new System.Numerics.Vector3((float)playerMs2.X, (float)playerMs2.Y, (float)playerMs2.Z),
            FunctionCubeDistance, OwnCurStateIdNow == 0x29, OwnAccountId);
    }

    /// <summary>FunctionCubeAction::vfunc_3 (@0x14095b6b0, actionkeyobject.cpp:2110-2119): clears the polled cube when another
    /// action takes the key.</summary>
    public void ClearFunctionCubePoll() => functionCubeAction.Clear();

    /// <summary>SetEntityHighlight on the polled function cube (cell key, on): the field's outline of it
    /// (<see cref="Ms2.Ui.FunctionCubeActionState.Highlight"/>).</summary>
    public System.Action<int, bool> FunctionCubeHighlight
    {
        get => functionCubeAction.Highlight;
        set => functionCubeAction.Highlight = value;
    }

    /// <summary>FunctionCubeAction::vfunc_2 (@0x14095b280, actionkeyobject.cpp:2064-2089) -> CFunctionCubeObject::vfunc_8
    /// (@0x1412265d0, functioncubeobject.cpp:608-621): Space press on the polled function cube.</summary>
    public bool UseFunctionCube()
    {
        if (OwnPlayer == null || game == null) return false;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null) return false;
        bool ownFreeBuild = CubeMap != null && CubeMap.PlotMode == 1 && CubeMap.Owner == OwnAccountId;
        var mount = player?.Mount;
        bool sent = functionCubeAction.TryUse(cubes, ownFreeBuild, mount != null, mount?.Data != null,
            mount?.Data?.Type ?? 0, mount?.Data?.EnableRideOffUI ?? false, Send,
            id => SystemNoticeSink?.Invoke(Ms2.Ui.Hud.MessageBoxData.Common(id)));
        if (LiveCheck) GD.Print($"live: function cube use {functionCubeAction.CurrentId}: {(sent ? "sent" : "not sent")}");
        return sent;
    }

    /// <summary>MyPC::SendRequestHome (@0x14152a240, mypc.cpp:3162-3169), the game menu's go home: RequestHome u8 3, i32 the
    /// model house picked for a first home (-1 none).</summary>
    public void SendHomeWarp(int template = -1)
    {
        if (game != null) Send(new HomeWarpRequest(template));
    }

    /// <summary>MyPC::FUN_14152feb0 (@0x14152feb0, mypc.cpp:4151-4190), the build mode asked with a cube: RequestSetCraftMode
    /// u8 mode, u8 1, the CubeItemInfo. A scripted start with <paramref name="itemId"/> as the palette's selected cube: its
    /// furnishing storage stack when there is one (uid 0 otherwise: the place buys it from the furnishing shop). The same
    /// function as <see cref="SendCraftModeEnter"/>, so the same build cell rebuild and check run first
    /// (<see cref="CraftModeCellsAllow"/>). Returns whether a request went out.</summary>
    public bool SendCraftModeStart(int itemId)
    {
        if (game == null || Me.Dead || !CraftModeCellsAllow()) return false;
        long uid = 0;
        foreach (var (u, id) in StoredFurnishing) if (id == itemId) { uid = u; break; }
        Send(new CraftModeStartRequest(1, new CubeItemInfo { ItemId = itemId, InstanceId = uid, Count = 1 }));
        return true;
    }

    /// <summary>FUN_14152feb0's cell pass (mypc.cpp:4156-4166): FUN_1410cd440 rebuilds the build cells around the plots the
    /// pc may build on (<see cref="Ms2.Ui.CubeCellMap.RebuildBuildCells"/>; the craft's guide and column checks read them,
    /// <see cref="Ms2.Ui.CubeCraftState.LiftStep"/>), then outside a massive construction (FUN_1408a07b0) the pc's cell must
    /// be one of them (FUN_1410cdd80, <see cref="Ms2.Ui.CubeCellMap.InBuildCells"/>), else build notice 0x3c. A field
    /// without a cube map has no such cell.</summary>
    bool CraftModeCellsAllow()
    {
        var cells = FieldCubeCells();
        RebuildBuildCells(cells);
        if (Construction.IsMassiveConstruction((uint)(fieldEntry.Current?.MapId ?? 0), serverChannel, accountId)) return true;
        if (cells != null && OwnPlayer != null && cells.InBuildCells(OwnMs2Point())) return true;
        ShowBuildNotice(BuildModeAskRefusedNotice);
        return false;
    }

    /// <summary>RequestCube mode 1 (<see cref="CubeCraftItemRequest"/>) for <paramref name="itemId"/> after the palette has opened.</summary>
    public void SendCraftSelect(int itemId)
    {
        long uid = 0;
        foreach (var (u, id) in StoredFurnishing) if (id == itemId) { uid = u; break; }
        if (game != null) Send(new CubeCraftItemRequest(new CubeItemInfo { ItemId = itemId, InstanceId = uid, Count = 1 }));
    }

    /// <summary>MyPC::FUN_14152feb0 (@0x14152feb0, mypc.cpp:4151-4191) with mode 1 and no palette ask (the home menu's build mode,
    /// <see cref="HomeMenuHost.EnterCraftMode"/>): nothing for a dead pc (:4153-4154 returns 0 for modes 1 and 2); RequestSetCraftMode 1 with the holder's first cube
    /// the space allows (<see cref="CraftHolder"/>, CubeHolderManager::FUN_1410b50d0), or without a cube (u8 0) when there is none.
    /// Returns whether a request went out.
    /// The checks run in the client's order (<see cref="Ms2.Ui.CraftModeEnter"/>): the build cells are rebuilt and checked
    /// (<see cref="CraftModeCellsAllow"/>), a mounted pc sends SendRequestRideMode1(0) first (refused: nothing more), and a pc held
    /// on to a riding pc (<see cref="OwnHoldsRidee"/>) sends nothing.
    /// </summary>
    public bool SendCraftModeEnter()
    {
        if (game == null) return false;
        if (Ms2.Ui.CraftModeEnter.Check(1, Me.Dead, CraftModeCellsAllow, player?.Mount != null, SendRideOffNoAction, OwnHoldsRidee)
            != Ms2.Ui.CraftModeEnter.Outcome.Send) return false;
        var holder = CraftHolder;
        holder.LoadCubes(new Ms2.Ui.Hud.CubePaletteFilter());
        Send(new CraftModeStartRequest(1, holder.SelectFirstAllowed()));
        return true;
    }

    Ms2.Ui.Hud.CubeHolder craftHolder;

    /// <summary>The client's one CubeHolderManager selection, the guide's GetSelectedItemId: the build entry's holder
    /// (<see cref="CraftHolder"/>) and each opened palette's holder report to it; with no palette open the craft's new item
    /// (SetCurrentItem, cubecraft_2.cpp:720-722) goes to the build entry's holder.</summary>
    internal readonly Ms2.Ui.Hud.CubeSelection CubeSelection;

    /// <summary>
    /// CubeHolderManager's holder for the build mode entry: the default palette list of the current field (the storage stacks,
    /// the stock, then the table's install items, sorted), whose first cube IsItemAllowedInCurrentSpace allows FUN_1410b50d0
    /// takes (none while holding a lift; else the item's install space covers the field's indoor mask). The palette dialog
    /// keeps its own holder and filter; this one loads the default list for each entry, the list the client's holder has
    /// before the palette first opens. Made once per session.
    /// </summary>
    Ms2.Ui.Hud.CubeHolder CraftHolder => craftHolder ??= CubeSelection.Track(new Ms2.Ui.Hud.CubeHolder(new Ms2.Ui.Hud.CubePaletteContext
    {
        Tables = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage),
        Stock = Furnishing,
        HasPc = () => player != null,
        PcVip = () => 0,   // PC::FUN_141663080 reads m_n119c, set only on the Tencent build
        CubeLocked = CubeCraft.IsItemLocked,
        PlotMode = () => CubeMap?.PlotMode ?? 0,
        PlacedById = id => player?.Cubes?.Cells?.CountCubesByItemId(id) ?? 0,
        PlacedByIdAndOwner = (id, look) => player?.Cubes?.Cells?.CountCubesByItemIdAndOwner(id, look) ?? 0,
        PlacedByUid = uid => player?.Cubes?.Cells?.HasInstance(uid) ?? 0,
        Field = CurrentFieldData,
        GradeCleared = (id, grade) => Achieves.IsGradeCleared(id, grade),
        AchieveLocks = id => Achieves.Find(id) is { Data.Locking: not 0 },
        CraftMode = () => CubeCraft.Current?.Mode ?? 0,
        InOwnersHouse = () => Housing.InOwnersHouse,
    }));

    /// <summary>The field facts a placed cube's house effect reads (FUN_1410c06b0, cubemapinformationservice_3.cpp:5107-5117):
    /// the field has a UGC map (f218), it is indoors (f208->IsIndoor), the own account.</summary>
    public Ms2.Ui.CubeSetEffects.HouseFacts CubeHouseFacts()
        => new(UgcMaps()?.HasMap(fieldEntry.Current?.MapId ?? 0) == true, CurrentFieldData()?.IsIndoor == true, accountId);

    /// <summary>FUN_1410cd440 for the field's cube map (<see cref="Ms2.Ui.CubeCellMap.RebuildBuildCells"/>).</summary>
    void RebuildBuildCells(Ms2.Ui.CubeCellMap cells) => cells?.RebuildBuildCells(accountId, craftOwnerPass, CubeMap?.MapId ?? 0,
        CurrentFieldData()?.IsIndoor == true, UgcMaps(), fieldEntry.Current?.MapId ?? 0);

    /// <summary>FUN_1410c3670's tail (cubemapinformationservice_3.cpp:4787-4794), after the area rule ran: the owner building
    /// gets the build cells rebuilt (<see cref="Ms2.Ui.CubeCellMap.AreaRuleRebuildsBuildCells"/>).</summary>
    void AreaRuleTail()
    {
        var cells = FieldCubeCells();
        if (cells != null && cells.AreaRuleRebuildsBuildCells(accountId, craftOwnerPass, CubeCraft.InCubeMode, CubeCraft.Active(Me.Dead)?.Mode))
        {
            RebuildBuildCells(cells);
            BuildGuides(false);
            BuildGuides(true);
        }
    }

    /// <summary>PC::vfunc_135's housing step for the own pc (pc.cpp:3083-3089), after the mode is set: nothing on a dead pc
    /// (the call returns first, :3070), the build guide lines off for cube mode 0, on for a craft mode other than 2.</summary>
    void BuildGuidesAfterMode(int cubeMode, int craftMode)
    {
        if (Me.Dead) return;
        if (cubeMode == 0) BuildGuides(false);
        else if (craftMode != 2) BuildGuides(true);
    }

    /// <summary>FUN_1410cc160 for the field's cube map (<see cref="Ms2.Ui.PlotBuildGuides"/>): the account, the owner pass,
    /// the cube map's map id, the field's UGC map (sellType, heightLimit) and indoor flag, and the field's boundary marks.</summary>
    void BuildGuides(bool on)
    {
        var field = triggerFieldOf(this);
        if (field?.BuildGuides?.Guides is not { } guides) return;
        if (!on) { guides.Off(); return; }
        var cells = FieldCubeCells();
        var ugc = UgcMaps();
        int fieldId = fieldEntry.Current?.MapId ?? 0;
        bool indoor = CurrentFieldData()?.IsIndoor == true;
        guides.On(cells, new Ms2.Ui.PlotBuildGuides.Context
        {
            AccountId = accountId,
            OwnerPass = craftOwnerPass,
            Block = CubeMap?.MapId ?? 0,
            SellTypeOf = g => ugc?.SellTypeOf(fieldId, g),
            Indoor = indoor,
            HeightOf = g => indoor ? cells?.Height ?? 0 : ugc?.HeightLimitOf(fieldId, g) ?? 0,
            HideMarks = g => field.PlotMarks?.Marks.Hide(g),
        });
        if (LiveCheck) GD.Print($"live: build guides {guides.Guides.Count}");
    }

    /// <summary>MyPC::FUN_14152feb0's notice for a pc off its plots (mypc.cpp:4165, ShowBuildNotice(0x3c)).</summary>
    public const int BuildModeAskRefusedNotice = 0x3c;

    // FUN_1410cd440's owner pass beside the account: the house owner (IsHousingOwner) or the second owner (FUN_140930d20)
    System.Func<long, bool> craftOwnerPassFn;
    System.Func<long, bool> craftOwnerPass => craftOwnerPassFn ??= id => Housing.IsHousingOwner(id) || Housing.IsSecondOwner(id);

    /// <summary>The point on top of the middle cube of the own plot on this field (<see cref="Ms2.Ui.CubeCellMap.OwnedPlotCell"/>),
    /// for the live harness's GM placement; null without one.</summary>
    public System.Numerics.Vector3? OwnPlotStandPoint()
    {
        if (FieldCubeCells() is not { } cells || !cells.OwnedPlotCell(accountId, CubeMap?.MapId ?? 0, out var c)) return null;
        return new System.Numerics.Vector3(c.X * Ms2.Ui.CubeCell.Size, c.Y * Ms2.Ui.CubeCell.Size, (c.Z + 1) * Ms2.Ui.CubeCell.Size);
    }

    /// <summary>The own pc's point in game units (the live log).</summary>
    public System.Numerics.Vector3? OwnPoint => OwnPlayer == null ? null : OwnMs2Point();

    System.Numerics.Vector3 OwnMs2Point()
    {
        var g = OwnPlayer.GlobalPosition;
        return new System.Numerics.Vector3(g.X, -g.Z, g.Y);
    }

    /// <summary>MyPC::SendRequestMoveFieldMode3 / 4 / 5 (mypc.cpp:3098-3140: the return, decor planner and blueprint designer moves,
    /// <see cref="Ms2.Ui.PortalAction.SendMoveFieldHomeMode"/>). Returns whether the request went out.
    /// The lock test and its SendFunctionCube are FUN_141529ae0's (<see cref="Ms2.Ui.LivePortals"/>' CheckLock, which keeps its open item).</summary>
    public bool SendRequestMoveFieldMode(int mode) => game != null && PortalAction.SendMoveFieldHomeMode(mode);

    /// <summary>ConfirmPlacement's RequestCube 10 (<see cref="CubePlaceRequest"/>) for the held cube on the given cell, or on
    /// the cell in front of the own pc at its height. Returns the cell key, or -1 without a held cube.</summary>
    public int PlaceHeldCube((int X, int Y, int Z)? cell = null)
    {
        var item = CubeCraft.Current?.Item;
        if (item == null || OwnPlayer == null || game == null) return -1;
        int key;
        if (cell is { } c) key = Ms2.Ui.CubeCell.Key(c.X, c.Y, c.Z);
        else
        {
            var g = OwnPlayer.GlobalPosition;
            var at = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
            var f = -OwnPlayer.GlobalTransform.Basis.Z;
            key = Ms2.Ui.CubeCell.Key(at + new System.Numerics.Vector3(f.X, -f.Z, 0) * Ms2.Ui.CubeCell.Size + new System.Numerics.Vector3(0, 0, 10));
        }
        Send(new CubePlaceRequest(key, item, 0f));
        return key;
    }

    /// <summary>The nearest function cube of the field to the own pc (any state), or null.</summary>
    public Ms2.Ui.FunctionCubes.Cube NearestFunctionCube()
    {
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || OwnPlayer == null) return null;
        var g = OwnPlayer.GlobalPosition;
        return cubes.NearestUsable(new System.Numerics.Vector3(g.X, -g.Z, g.Y), float.MaxValue);
    }

    /// <summary>The trigger editor (UITriggerEditorDialog, 0x4e6b): opened by the own use reply that asks for it
    /// (CFunctionCubeObject::OpenTriggerEditor, functioncubeobject.cpp:1029-1040), its close sends FunctionCube mode 7
    /// (uitriggereditordialog.cpp:191-199); the cube labels follow it (UICubeUGCHead::CanShowLabel, uicubeugchead.cpp:83).</summary>
    public readonly Ms2.Ui.TriggerEditor TriggerEditor = new();

    /// <summary>The use reply's asks (FUN_14122f270 mode 6): the object store (sub-kind 4) opens through
    /// <see cref="ObjectStoreRequested"/>, the trigger editor (sub-kind 1) through <see cref="TriggerEditor"/>, the cube sub scene (5),
    /// home password (6) and summon (7) through their events, a web link through <see cref="FunctionCubeWebRequested"/>; the furniture
    /// state 0x29 is entered (<see cref="Player.EnterUseFurniture"/>) and, with the flag clear, left
    /// (<see cref="Player.LeaveUseFurniture"/>, functioncubeobject.cpp:2453-2456).</summary>
    void OnFunctionCubeUse(Ms2.Ui.FunctionCubes.UseResult r)
    {
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog && r.Dialog == Ms2.Ui.TriggerEditor.DialogSubKind) return;
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.UseFurniture && r.Cube != null && player != null && IsInstanceValid(player))
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube.Id} enters StateUseFurniture (0x29)");
            player.EnterUseFurniture(r.Cube.Id, FieldCubeCells()?.Functions);
            return;
        }
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.LeaveFurniture && player != null && IsInstanceValid(player))
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube?.Id} leaves StateUseFurniture (0x29)");
            player.LeaveUseFurniture();
            return;
        }
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog && r.Dialog == 4 && ObjectStoreRequested != null)
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube.Id} opens the object store of item {r.Cube.ItemId}");
            ObjectStoreRequested(r.Cube);
            return;
        }
        // OpenSubKindDialog cases 6 / 7 (functioncubeobject.cpp:896-917): OpenHomePassword (0x4ed6, SetPassword) and OpenHomeSummon
        // (0x4ede, SetName), both with the cube's id
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog && r.Dialog == 6 && HomePasswordRequested != null)
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube.Id} opens the home password");
            HomePasswordRequested(r.Cube.Id);
            return;
        }
        // case 5 (:908-909): OpenCubeSubScene, the beauty scene 0x620001f with "setCubeID"
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog && r.Dialog == 5 && CubeSubSceneRequested != null)
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube.Id} opens the cube sub scene");
            CubeSubSceneRequested(r.Cube.Id);
            return;
        }
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog && r.Dialog == 7 && HomeSummonRequested != null)
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube.Id} opens the home summon");
            HomeSummonRequested(r.Cube.Id);
            return;
        }
        if (r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenWeb && FunctionCubeWebRequested != null && r.Cube != null)
        {
            if (LiveCheck) GD.Print($"live: function cube {r.Cube.Id} opens web type {r.Cube.Data?.WebOpenType}");
            FunctionCubeWebRequested(r.Cube);
            return;
        }
        GD.Print($"live: function cube {r.Cube.Id} asks {r.Action}{(r.Action == Ms2.Ui.FunctionCubes.UseAction.OpenDialog ? $" {r.Dialog}" : "")}, not applied");
    }

    /// <summary>CubeMapInformationService::CountCubes (cubemapinformationservice_3.cpp:834-845): the cubes of the field's map that are placed
    /// ones (field48 set by CreateCube, not the map's own cubes). 0 without a field.</summary>
    public int PlacedCubeCount => FieldCubeCells()?.PlacedKeys.Count ?? 0;
    /// <summary>CubeMapInformationService::FUN_1410ce310 (cubemapinformationservice_3.cpp:1426-1437): the placed cubes whose item is a maid npc
    /// (<see cref="Ms2.Ui.CubeBuildValidator.IsMaidNpcItem"/>).</summary>
    public int MaidCubeCount
    {
        get
        {
            if (FieldCubeCells() is not { } cells) return 0;
            int n = 0;
            foreach (int key in cells.PlacedKeys)
                if (cells.TryCubeItemAtKey(key, out var it) && it != null
                    && Ms2.Ui.CubeBuildValidator.IsMaidNpcItem(it.ItemId, cubeItemDataOf, cubeObjectDataOf)) n++;
            return n;
        }
    }

    /// <summary>Without the field's cube map no function cube is known: a state record then reads its id and is dropped, as
    /// ReadCubeState does for an id the service does not hold (functioncubeobject.cpp:2603-2625).</summary>
    static readonly System.Func<string, bool> noCubeKnown = _ => false;

    /// <summary>The manufacture dialog's workbench check: CubeMapInformationService::FUN_1410d2fb0(DAT_143ab2820, category)
    /// (uimanufacturedialog.cpp:689, manufacturemanager.cpp:327) on the field's cube map: the own account's plot, the cube map's
    /// map id (f1b0), the field's indoor flag and UGC map. Ok when the count is above 0.</summary>
    public (bool Ok, int Code) Workbench(int category)
    {
        var cells = FieldCubeCells();
        if (cells == null) return (false, 0);
        int n = cells.WorkbenchCount(accountId, category, CubeMap?.MapId ?? 0, CurrentFieldData()?.IsIndoor == true, UgcMaps(),
            fieldEntry.Current?.MapId ?? 0, workbenchIconOf);
        return (n > 0, n);
    }
    static readonly System.Func<int, int> workbenchIconOf = id => ItemDataOf(id)?.IconCode ?? 0;

    internal Ms2.Ui.CubeCellMap FieldCubeCells() => triggerField != null && IsInstanceValid(triggerField) ? triggerField.Cubes?.Cells : null;

    /// <summary>The loaded field's plot tables (CubeMapInformationService fe8 / f138) for the plot window; null without a field.</summary>
    public Ms2.Ui.CubePlots FieldPlots => FieldCubeCells()?.Plots;

    /// <summary>Cubes were made in the field (CubeMapInformationService FUN_1410cf5c0, cubemapinformationservice_3.cpp:5701-5705):
    /// in the loaded field with the timer flag clear, the field entry is answered (<see cref="Ms2.Net.FieldEntry.CubesMade"/>).</summary>
    void FieldCubesMade(int made)
    {
        bool first = !fieldEntry.Answered;
        FieldAnswered(fieldEntry.CubesMade(made, Send), first);
    }

    /// <summary>LoadUgcMap (RecvOp 0x7D), CSceneStateGame::OnLoadUgcMap @0x14170e800 (scenestategame.cpp:2172-2331): read in
    /// full; in the loaded field mode 0 answers the field entry, another mode waits for the cubes
    /// (<see cref="Ms2.Net.FieldEntry.LoadUgcMap"/>). In either mode the owner, area and height go to the field's cube map and,
    /// with the house info, the area rule runs (:2247-2264 and :2298-2310, <see cref="Ms2.Ui.CubeCellMap.SetHome"/>).
    /// The other setters are <see cref="Ms2.Net.CubeMapInfo.Apply"/> (the map, plot, name, message, scores, plot mode, area,
    /// height, the rule's three bytes and the permission flags / values, FUN_1410c3e40 / FUN_1410c3f10); the rule's own Apply
    /// (Unk_UhSetting::Apply, :2241) is <see cref="ApplyHomeSetting"/>; the designs and blueprints are read only for the
    /// own house (:2220, <see cref="UgcMapHome.Read"/>), so their add matches the owner test at :2265; the area rule
    /// FUN_1410c3670 is <see cref="Ms2.Ui.CubeCellMap.ApplyArea"/> with world/FieldCubes, then <see cref="AreaRuleTail"/>.</summary>
    void OnLoadUgcMap(Ms2.Net.Wire.RawPacket p)
    {
        var m = LoadUgcMap.Read(p.Reader(), accountId);
        // the client returns unless the world is loaded (state 4, :2174)
        if (m != null && fieldEntry.Loaded)
        {
            FieldCubeCells()?.SetHome(m.Home?.Owner ?? 0, m.Home?.Area ?? 10, m.Home?.Height ?? 5, m.Home != null, m.Home?.PlotMode ?? 0);
            if (m.Home != null) AreaRuleTail();   // FUN_1410c3670 ran with the house info (:2264 / :2310)
            // CMIS FUN_1410c3160(nE) / FUN_1410c3120(nD) in both modes (:2249-2250, :2295-2296); 0 without the house info
            homeUgcMap = m.Home?.PlotMap ?? 0;
            homeUgcGroup = m.Home?.PlotGroup ?? 0;
        }
        if (m?.Home is { } home && fieldEntry.Loaded) ApplyHomeSetting(home.Background, home.Lighting, home.Camera);   // :2241 Unk_UhSetting::Apply
        bool first = !fieldEntry.Answered;
        var answer = fieldEntry.LoadUgcMap(m, Send);
        // Fire UgcMapHomeSet after fieldEntry.LoadUgcMap updates CubeMap.Owner/Name so subscribers (e.g. minimap ReportVisible) read the new plot owner
        if (m != null && fieldEntry.Loaded) UgcMapHomeSet?.Invoke();
        GD.Print($"live: LoadUgcMap mode {m.Mode} map {m.MapId}{(m.Home != null ? ", with the house info" : "")}"
            + (answer != null ? ", field entry answered" : fieldEntry.Loaded ? ", waiting for the cubes" : ", field not loaded: dropped"));
        FieldAnswered(answer, first);
    }

    /// <summary>ResponseCube 0x14 (scenestategame.cpp:10199-10244): the info is the local player's when its owner id is the local object's
    /// (<see cref="Ms2.Ui.OwnHome.Apply"/>); then <see cref="HomeInfoApplied"/> for the callers.
    /// With no home and in cube mode the client sends SendCraftModeOff (:10238-10239, <see cref="SendCraftModeOff"/>).
    /// Last, the taxi re-run (:10240-10241, <see cref="HomeTaxiRerun"/>).
    /// The info arms the decorating exp notice (FUN_1410d5ae0(1), :10229, <see cref="Ms2.Net.CubeMapInfo.ConstructExpNoticeArmed"/>).
    /// STILL-OPEN: UIUGCEventDispatcher::vfunc_7 is not ported.</summary>
    void OnHomeInfo(ResponseCubeHomeInfo m)
    {
        if (!Home.Apply(m, selfObject, out bool changed)) return;
        CubeMap.ConstructExpNoticeArmed = true;
        GD.Print($"live: home info plot {m.PlotId} home expiry {m.HomeExpiry} open type {m.OpenType} changed {changed}");
        HomeInfoApplied?.Invoke(changed);
        if (Home.HasNoHome && CubeCraft.InCubeMode) SendCraftModeOff();
        HomeTaxiRerun?.Invoke(m.Result == 0);
    }

    /// <summary>What a home reply asks the home info dialog (0x4ed8, GetHomeInfoDialog) to redraw, when it is up.</summary>
    public enum HomeInfoRefresh { Address, Notice, Score, Balance, Helpers, BankCooldown, DoctorCooldown }

    /// <summary>A home reply changed what the home info dialog shows; the HUD passes it to the dialog when it is up.</summary>
    public event Action<HomeInfoRefresh> HomeInfoRefreshed;

    /// <summary>The own pc's last home bank and doctor calls (PC m_n1184 / m_n1188): seeded by the own user add, set by
    /// HomeBank / HomeDoctor.</summary>
    public readonly Ms2.Ui.HomeCooldowns HomeCooldowns = new();

    /// <summary>OnHomeBank's OpenDialog(0x4e47): the server called the home bank; the HUD opens the bank.</summary>
    public event Action HomeBankOpened;

    /// <summary>ResponseCube 0x35 (scenestategame.cpp:10590-10606): only for the own account, the house owner
    /// (<see cref="Housing"/>), then the cube map service's balance (FUN_1410d5700 / FUN_1410d5750) and the dialog's balance.</summary>
    void OnHouseOwner(ResponseCubeHouseOwner m)
    {
        if (m == null || m.AccountId != accountId) return;
        Housing.Apply(m, accountId);
        CubeMap?.SetBalance(m.Meso, m.Merat);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Balance);
    }

    /// <summary>ResponseCube 0x15 (:10246-10270): on success the name is taken only when the cube map's owner is the one sent
    /// (FUN_1410c3220), the dialog's address, then SetOwnerName on the plot list. An error shows its build notice only for the
    /// own pc's object id.</summary>
    void OnHomeName(ResponseCubeHomeName m)
    {
        if (m == null) return;
        if (m.Error != 0) { if (m.CharacterId == selfObject) ShowBuildNotice(m.Error); return; }
        if (CubeMap is not { } map || map.Owner != m.Owner) return;
        map.SetName(m.Name);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Address);
        FieldCubeCells()?.Plots.SetOwnerName(m.A, m.B, m.Name);
    }

    /// <summary>ResponseCube 0x1d (:10272-10287): on success the message (FUN_1410c32b0) and the dialog's notice; an error as
    /// 0x15's.</summary>
    void OnHomeMessage(ResponseCubeHomeMessage m)
    {
        if (m == null) return;
        if (m.Error != 0) { if (m.CharacterId == selfObject) ShowBuildNotice(m.Error); return; }
        CubeMap?.SetMessage(m.Message);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Notice);
    }

    /// <summary>ResponseCube 0x19 (:10320-10336): on success the own account's vote time (<see cref="Housing"/>), the dialog's
    /// score and vote button (FUN_1412c6070) and notice 0xb13; an error shows its build notice.</summary>
    void OnHomeVote(ResponseCubeHomeVote m)
    {
        if (m == null) return;
        if (m.Error != 0) { ShowBuildNotice(m.Error); return; }
        Housing.Apply(m, accountId);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Score);
        string text = MessageBoxData.Common(ResponseCubeHomeVote.VotedNotice);   // FUN_141275260(0xb13, 1, 1)
        if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
    }

    /// <summary>ResponseCube 0x1c (:10356-10365): the architect scores (FUN_1410c3410 / FUN_1410c3450) and the dialog's score.</summary>
    void OnHomeScore(ResponseCubeHomeScore m)
    {
        if (m == null) return;
        CubeMap?.SetArchitectScores(m.Score, m.Max);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Score);
    }

    /// <summary>ResponseCube 0x38 (:10791-10806): on success the house balance as the server sent it and the dialog's balance;
    /// an error shows its build notice and changes nothing.</summary>
    void OnHomeBudget(ResponseCubeHomeBudget m)
    {
        if (m == null) return;
        if (m.Error != 0) { ShowBuildNotice(m.Error); return; }
        CubeMap?.SetBalance(m.Meso, m.Merat);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Balance);
    }

    /// <summary>ResponseCube 0x39 / 0x3a (:10761-10789): on success the helper added (FUN_1410d57a0) or removed (FUN_1410d5830)
    /// and the dialog's helper list (FUN_1412c66c0); an error shows its build notice.</summary>
    void OnHomeHelper(ResponseCubeHomeHelper m)
    {
        if (m == null) return;
        if (m.Error != 0) { ShowBuildNotice(m.Error); return; }
        if (m.Mode == ResponseCubeHomeHelper.ModeAdd) CubeMap?.AddHelper(m.CharacterId);
        else CubeMap?.RemoveHelper(m.CharacterId);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Helpers);
    }

    /// <summary>ResponseCube 0x3b (:10808-10820): each helper added (no clear first, as in the client), then the dialog's list.</summary>
    void OnHomeHelpers(ResponseCubeHomeHelpers m)
    {
        if (m == null) return;
        foreach (long id in m.CharacterIds) CubeMap?.AddHelper(id);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.Helpers);
    }

    /// <summary>OnHomeBank (@0x141738290, scenestategame.cpp:6547-6563): with a local pc, its last bank call is the sent time,
    /// the store is reset (CStore::Reset, so the bank opens not ready and asks for its load), the bank opens and is marked the
    /// home's (the HUD's FUN_141b10ba0(1), the close ask's text), and the dialog's bank cooldown starts.</summary>
    void OnHomeBank(HomeServiceUsed m)
    {
        if (m == null || selfObject < 0) return;
        HomeCooldowns.SetBank(m.Time);
        Storage.Reset();
        HomeBankOpened?.Invoke();
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.BankCooldown);
    }

    /// <summary>OnHomeDoctor (@0x141738380, :6566-6576): with a local pc, its last doctor call is the sent time and the dialog's
    /// doctor cooldown starts.</summary>
    void OnHomeDoctor(HomeServiceUsed m)
    {
        if (m == null || selfObject < 0) return;
        HomeCooldowns.SetDoctor(m.Time);
        HomeInfoRefreshed?.Invoke(HomeInfoRefresh.DoctorCooldown);
    }

    /// <summary>MyPC::SendCraftModeOff (@0x141530200, mypc.cpp:4501): nothing without an active cube craft (GetActiveCubeCraft @0x141530290: not dead,
    /// in cube mode, then the craft) or when the craft is the lift's mode 2 (FUN_1410aa1f0); else RequestSetCraftMode 0, 0. Returns whether it sent.</summary>
    public bool SendCraftModeOff()
    {
        if (!CubeCraft.CanSendCraftModeOff(Me.Dead)) return false;
        Send(new CraftModeOffRequest());
        return true;
    }

    /// <summary>GameEvent 0xB2 (GameEventManagerCli::Dispatch, gameeventmanagercli.cpp:77): the shutdown events are applied.
    /// Every entry is read with its type's layout; Truncated only for a name no class is registered under, where the client
    /// returns too (:144-147).</summary>
    void OnGameEvent(GameEventMessage m)
    {
        InteractShutdowns.Apply(m);
        Construction.Apply(m);
        HotTimes.Apply(m);
        Notices.Apply(m);
        SaleEvents.Apply(m);
        NpcShopEvents.Apply(m);
        BeautySales.Apply(m);
        EnchantEvents.Apply(m);
        GuildEvents.Apply(m);
        MesoRevivals.Apply(m);
        MasteryReduce.Apply(m);
        LapenshardUpgradeSales.Apply(m);
        GameRuleSales.Apply(m);
        UgcMapSales.Apply(m);
        TransferItemBound.Apply(m);
        ExchangeScrollSales.Apply(m);
        EventFieldPopups.Apply(m);
        ShutdownItems.Apply(m);
        SaleItemsRestricted.Apply(m);
        QuestRewards.Apply(m);
        LevelUpPackage.Apply(m);
        BlueMarble.Apply(m);
        StampEvents.Apply(m);
        DungeonExtraRewards.Apply(m);
        DungeonRoomEvents.Apply(m);
        Attend.Apply(m);
        MentoringValue.Apply(m);
        CoupleDanceValue.Apply(m);
        StarShop.Apply(m);
        UserConditions.Apply(m);
        ItemBoxes.Apply(m);
        Snowmen.Apply(m);
        ItemBuffs.Apply(m);
        Bingos.Apply(m);
        FinishPaybacks.Apply(m);
        MapleSurvivalPassBundle.Apply(m);
        EventStates.Apply(m);
        Festivals.Apply(m);
        UgcCommendations.Apply(m);
        BattlePetSpawns.Apply(m);
        TimeRuns.Apply(m);
        CashAttends.Apply(m);
        BurningLevelups.Apply(m);
        FieldEffectEvents.Apply(m);
        GameMenuPopups.Apply(m);
        SaleHousings.Apply(m);
        WorldmapEventIcons.Apply(m);
        CustomTriggerStrings.Apply(m);
        StringUpdates.Apply(m);
        Ontime.Apply(m);
        LongTermAttends.Apply(m);
        DtRewards.Apply(m);
        Rps.Apply(m);
        CollectItemGroups.Apply(m);
        Galleries.Apply(m);
        EpicRestarts.Apply(m);
        ArcadeOpens.Apply(m);
        GD.Print($"live: GameEvent kind {m.Kind}: {m.Shutdowns.Count} shutdown events, {m.HotTimes.Count} hot times, {m.RemovedIds.Count} removed{(m.Truncated ? ", stopped at an unregistered type" : "")}");
    }

    void OnInteractNpc(InteractNpcMessage m)
    {
        bool applied = InteractNpcs != null && InteractNpcs.Apply(m);
        GD.Print($"live: InteractNpc npc {m.ObjectId} talkable {(m.HasTalkable ? m.Talkable.ToString() : "-")}{(applied ? "" : " (no such npc)")}");
    }

    /// <summary>
    /// Per-frame action-key poll before the portal, by ascending action key: GatheringAction (4), HoldAction (6,
    /// <see cref="PollHold"/>), QuestUserFindAction (7, <see cref="PollQuestUserFind"/>), TaxiStationAction (8,
    /// <see cref="PollTaxi"/>), PullObjectWeaponAction (0xd), InteractNpcAction
    /// (0x11, <see cref="LiveInteractNpc.Poll"/>), InteractAction (0x12). 0 B/frame.
    /// </summary>
    public bool PollInteract(Vec3 at) => PollInteract(at, at);

    /// <summary>As <see cref="PollInteract(Vec3)"/>, with the npc search from <paramref name="npcAt"/> (the ridee's
    /// position when riding, WorldService::FindNearestNpc via worldservice_1.cpp:9679-9682).</summary>
    public bool PollInteract(Vec3 at, Vec3 npcAt) => PollInteract(at, npcAt, 0f, null);

    /// <summary>As the other overload, with PullObjectWeaponAction's (key 0xd) cell search and range from <paramref name="npcAt"/>
    /// (the ridee's point when riding: FUN_140959eb0 runs GetCellInFrontOfActor on the ridee and measures from
    /// PCBase::FUN_1416767d0, actionkeyobject.cpp:1834-1838, :1876) and the facing <paramref name="rotZDegrees"/> (the ridee's
    /// when riding) over <paramref name="cubes"/>; null cubes: no pull.</summary>
    public bool PollInteract(Vec3 at, Vec3 npcAt, float rotZDegrees, ICubeCells cubes)
    {
        taxiAt = at;
        pullFrom = new System.Numerics.Vector3((float)npcAt.X, (float)npcAt.Y, (float)npcAt.Z);
        pullRotZ = rotZDegrees;
        pullCubes = cubes;
        taxiPoll ??= PollTaxi;
        holdPoll ??= PollHold;
        userFindPoll ??= PollQuestUserFind;
        pullPoll ??= PollPullWeapon;
        return InteractKey.Poll(InteractObjects, InteractNpcs, at, npcAt, holdPoll, userFindPoll, taxiPoll, pullPoll,
            out npcPolled, out holdPolled, out userFindPolled, out taxiPolled, out pullPolled);
    }

    readonly QuestUserFindAction questUserFind = new();
    readonly System.Collections.Generic.List<UserFindCandidate> userFindCandidates = new();
    bool userFindPolled;
    Func<bool> userFindPoll;
    float? userFindRange;
    int userFindCaptionQuest;
    long userFindCaptionChar;
    string userFindCaptionName;
    string userFindCaption;

    /// <summary>True when QuestUserFindAction (key 7) won the last <see cref="PollInteract"/>.</summary>
    public bool UserFindPolled => userFindPolled;

    /// <summary>QuestUserFindAction::vfunc_1 (@0x14095fe10, actionkeyobject.cpp:3010-3030): checks active incomplete
    /// user_find (0x11f) quests against live remote PCs within Client::Constants::InteractionDistance. 0 B when no
    /// user_find quest is active.</summary>
    bool PollQuestUserFind()
    {
        if (remote == null || Me?.User is not { } me || Me.Dead || player == null || !IsInstanceValid(player))
        {
            ClearQuestUserFind();
            return false;
        }
        Ms2.Quest.QuestTable table;
        try { table = NpcTalk.ClientQuests(PackSet.Shared(Settings.DataDir)); }
        catch { ClearQuestUserFind(); return false; }
        if (!QuestUserFindAction.HasActiveUserFindQuest(table, Quests))
        {
            ClearQuestUserFind();
            return false;
        }
        userFindRange ??= Constants()?.Float("InteractionDistance", 0f) ?? 0f;
        int mapType = CurrentFieldData()?.MapType ?? 0;
        remote.FillUserFindCandidates(userFindCandidates);
        return questUserFind.Poll(mapType, me.CharacterId, me.Gender, pullFrom, userFindRange.Value, table, Quests, userFindCandidates, localPlayerDead: Me.Dead);
    }

    /// <summary>QuestUserFindAction::vfunc_2 (@0x14095ff70, actionkeyobject.cpp:3033-3043): sends SendOp::Quest mode 0x1c
    /// with the polled quest id and target player's character id when the target is still in the field.</summary>
    public void UseQuestUserFind()
    {
        if (remote == null || Me.Dead) return;
        var req = questUserFind.Use(remote.HasUserByCharacter);
        if (req == null) return;
        if (LiveCheck) GD.Print($"live: QuestUserFind quest {req.QuestId} target {req.CharacterId}");
        Send(req);
    }

    /// <summary>QuestUserFindAction::vfunc_6 (@0x140960040, actionkeyobject.cpp:3046-3059): cached caption for the polled target.</summary>
    string QuestUserFindCaption()
    {
        if (remote == null || questUserFind.TargetCharacterId == 0 || questUserFind.QuestId == 0) return "";
        string name = remote.UserNameByCharacter(questUserFind.TargetCharacterId);
        if (string.IsNullOrEmpty(name)) return "";
        name = Ms2Godot.Ui.StreamerView.ShownName(name);
        if (questUserFind.QuestId != userFindCaptionQuest || questUserFind.TargetCharacterId != userFindCaptionChar
            || name != userFindCaptionName || userFindCaption == null)
        {
            userFindCaptionQuest = questUserFind.QuestId;
            userFindCaptionChar = questUserFind.TargetCharacterId;
            userFindCaptionName = name;
            var t = CaptionTables();
            userFindCaption = QuestUserFindAction.Caption(questUserFind.QuestId, name, t.Common);
        }
        return userFindCaption;
    }

    /// <summary>The billboard action's poll (key 0x18, after the portal; 0 B/frame).</summary>
    public bool PollInteractBillBoard(Vec3 at) => InteractObjects != null && InteractObjects.PollBillBoard(at);

    /// <summary>The lift action's poll (LiftCubeAction key 0x15, after the portal; 0 B per poll), from the player's point or the
    /// ridee's when riding (PCBase::FUN_1416767d0, pcbase.cpp:3235).</summary>
    public bool PollLift(Vec3 at) => Liftables.Poll(at);

    /// <summary>PutDownLiftableAction::vfunc_2 (@0x14095ad50): ConfirmPlacement on the active cube craft; RequestCube 10 / 15
    /// (or 11 / 16 for an attachable item in craft mode 2) goes out when it gets that far.</summary>
    public Ms2.Ui.CubeCraftState.PlacementStop ConfirmPlacement()
    {
        EnsureCubeLocks();
        var stop = CubeCraft.ConfirmPlacement(Me.Dead, ItemDataOf, out var send);
        GD.Print(send switch
        {
            CubePlaceRequest p => $"live: RequestCube mode {p.Mode} cell 0x{p.CellKey:x} item {p.Item?.ItemId ?? 0} yaw {p.Yaw}",
            CubeAttachRequest a => $"live: RequestCube mode {a.Mode} cell 0x{a.CellKey:x} item {a.Item?.ItemId ?? 0} angle {a.Angle} side {a.Side}",
            _ => $"live: put-down stopped: {stop}",
        });
        if (send != null) Send(send);
        int notice = Ms2.Ui.CubeCraftState.NoticeOf(stop);
        if (notice != 0) ShowBuildNotice(notice);
        // FUN_141275260(0x6c9, 1, 1), then PlaySystemSound(DAT_143acf6b8, "") (cubecraft_2.cpp:1041-1042)
        if (stop == Ms2.Ui.CubeCraftState.PlacementStop.SameItemHeld) ShowSameItemHeld();
        return stop;
    }

    /// <summary>FUN_141275260(0x6c9, 1, 1) then the NoBuild system sound: ConfirmPlacement's same item in craft mode 2
    /// (cubecraft_2.cpp:1041-1042) and a refused place answer while the craft holds a lift (scenestategame.cpp:10024-10025,
    /// :10132-10133).</summary>
    void ShowSameItemHeld()
    {
        string text = MessageBoxData.Common(Ms2.Ui.CubeCraftState.SameItemHeldText);
        if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
        FieldAudio.Instance?.PlayUi(BuildNotice.NoBuild);
    }

    /// <summary>CMIS f1b8 (nE) and f1b4 (nD) of the last LoadUgcMap (<see cref="Ms2.Ui.CubeBuildContext.HomeUgcMap"/>).</summary>
    int homeUgcMap, homeUgcGroup;

    Ms2.Formats.World.UgcMapTable ugcMaps;
    bool ugcMapsTried;
    /// <summary>The UGC map table (GetUGCMap's cache), made once; null when the packs do not open (tried once, not per frame).</summary>
    public Ms2.Formats.World.UgcMapTable UgcMaps()
    {
        if (ugcMapsTried) return ugcMaps;
        ugcMapsTried = true;
        try { ugcMaps = new Ms2.Formats.World.UgcMapTable(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)); }
        catch (System.Exception e) { GD.Print($"live: UGC map table unavailable ({e.Message})"); }
        return ugcMaps;
    }

    float? constructUgcDistance;
    /// <summary>Client::Constants ConstructUgcDistance (unit_1402ab440_constantsblocks.cpp:777), read once constants are available.</summary>
    float ConstructUgcDistance() => Ms2.Ui.SalePosts.ReadConstructUgcDistance(ref constructUgcDistance, Constants);

    /// <summary>The own pc's current MS2 position (PCBase::vfunc_18): uses the pending unsnapped FieldAddUser position while
    /// the new body has not bound yet (client sets position at scenestategame.cpp:11146-11181 before vfunc_135 at :11192,
    /// though SetMyPC runs in OnObjectCreated at :11214), else the bound player's point.</summary>
    System.Numerics.Vector3? OwnMs2Position()
    {
        if (selfAddAt is { } add) return add.Position;
        if (player == null || !IsInstanceValid(player)) return null;
        var ridee = player.Mount?.Visual;
        var p = FieldPortals.ToMs2(ridee != null && IsInstanceValid(ridee) ? ridee.GlobalPosition : player.GlobalPosition);
        return new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z);
    }

    /// <summary>
    /// (a) of <see cref="CubeCraftState.ConstructionUnlock"/>, CMIS FUN_1410d55d0(field, FUN_1408a18d0's block)
    /// (<see cref="CubeCraftState.IsAdminOnlyOnEnter"/>): indoors the house's pair (FUN_1408a06a0(f1b8, f1b4)), outdoors
    /// the nearest MS2SalePost entity's CubeSalableGroup (0x85ef19e7) within ConstructSearchRadius of the own pc (0 when none).
    /// </summary>
    bool? AdminOnlyOnEnter() => Ms2.Ui.CubeCraftState.IsAdminOnlyOnEnter(
        UgcMaps(),
        CurrentFieldData()?.IsIndoor,
        fieldEntry.Current?.MapId ?? 0,
        homeUgcMap,
        homeUgcGroup,
        triggerField != null && IsInstanceValid(triggerField) ? triggerField.SaleEffects?.Posts : null,
        OwnMs2Position(),
        ConstructUgcDistance());

    /// <summary>MyPC::vfunc_135's construction unlock on entering the cube mode (<see cref="CubeCraftState.ConstructionUnlock"/>):
    /// (a) <see cref="AdminOnlyOnEnter"/>, (b) the massive construction sets for the field (WorldService GetFieldId), the channel of the last
    /// ServerEnter (DAT_1439f4a7c) and the own account (DAT_143ab2820), (c) the own account's ignored construction lock.</summary>
    bool? ConstructionUnlockOnEnter() => CubeCraftState.ConstructionUnlock(AdminOnlyOnEnter(),
        Construction.IsMassiveConstruction((uint)(fieldEntry.Current?.MapId ?? 0), serverChannel, accountId),
        Construction.IsIgnoredConstructionLock(accountId));

    static readonly System.Func<int, Ms2.Ui.Items.ItemData> cubeItemDataOf = ItemDataOf;
    static readonly System.Func<int, Ms2.Formats.World.ObjectData> cubeObjectDataOf = CubeObjectDataOf;
    static Ms2.Formats.World.ObjectData CubeObjectDataOf(int objCode)
    {
        if (objCode == 0) return null;
        try { return Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ObjectDataOf(objCode); }
        catch (System.Exception e) { GD.Print($"live: object data unavailable ({e.Message})"); return null; }
    }

    /// <summary>What CUGCBuildValidatorCli reads besides the craft (<see cref="Ms2.Ui.CubeCraftState.BuildContext"/>), refilled
    /// each frame in the cube mode: the field's cube map, its data (the indoor mask, map type 3), the channel of the last
    /// ServerEnter, the massive construction for the field and the own account, the housing state and the housing table. One
    /// context is kept and its fields set, so the frame allocates nothing.</summary>
    void FillCubeBuildContext()
    {
        var ctx = CubeCraft.BuildContext ??= new Ms2.Ui.CubeBuildContext { ItemDataOf = cubeItemDataOf, ObjectDataOf = cubeObjectDataOf };
        ctx.AccountId = accountId;
        ctx.Cubes = FieldCubeCells();
        var field = CurrentFieldData();
        ctx.HasField = field != null;
        ctx.IndoorMask = field?.IndoorMask ?? 1;
        ctx.FieldIsHome = field?.MapType == 3;
        ctx.NoServerChannel = serverChannel == 0;
        ctx.Massive = Construction.IsMassiveConstruction((uint)(fieldEntry.Current?.MapId ?? 0), serverChannel, accountId);
        ctx.Housing = Housing;
        ctx.Table = CubeCraft.Locks?.Housing;
        ctx.Stock = Furnishing;
        ctx.UgcMaps = UgcMaps();
        ctx.FieldId = fieldEntry.Current?.MapId ?? 0;
        ctx.HomeUgcMap = homeUgcMap;
        ctx.HomeUgcGroup = homeUgcGroup;
        ctx.CubeMapId = CubeMap?.MapId ?? 0;
    }

    bool? housingLevelFeature;
    bool cubeLocksTriedThisField;
    /// <summary>Ensures <see cref="CubeCraft"/>'s lock tables are loaded (tried at most once per field so a broken pack does
    /// not retry per frame, while still covering build-mode entry or placement before FieldAnswered).</summary>
    void EnsureCubeLocks()
    {
        if (CubeCraft.Locks != null || cubeLocksTriedThisField) return;
        cubeLocksTriedThisField = true;
        CubeCraft.Locks = CubeLocks();
    }
    /// <summary>MyPC::FUN_1415302e0's inputs: the housing and interior tables, the housing state, feature 0xdb and the own
    /// trophies, and the game event list's ignored construction lock ids. Null when the tables do not load
    /// (<see cref="Ms2.Ui.CubeLock.WithTables"/>): the placement then stops at InventoryCheckOpen.</summary>
    Ms2.Ui.CubeLock CubeLocks()
    {
        var l = Ms2.Ui.CubeLock.WithTables(
            () => new Ms2.Formats.World.HousingTable(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)),
            () => new Ms2.Formats.World.CubeInteriorTable(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)),
            e => GD.Print($"live: housing tables unavailable ({e.Message}); cube placement stops at the inventory check"));
        if (l == null) return null;
        l.State = Housing;
        l.IsGradeCleared = Achieves.IsGradeCleared;
        l.IsFeatureEnabled = HousingFeature;
        l.IgnoredConstructionLock = Construction.IsIgnoredConstructionLock;
        return l;
    }

    bool HousingFeature(int id)
    {
        if (id != Ms2.Ui.CubeLock.HousingLevelFeature) return false;
        if (housingLevelFeature is { } known) return known;
        bool on = false;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabled(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[id - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); }
        housingLevelFeature = on;
        return on;
    }

    /// <summary>Unk_MyPCHousingSvc::ShowBuildNotice (<see cref="BuildNotice.Show"/>): the sound through the field audio's
    /// system sounds, the common string's text through <see cref="SystemNoticeSink"/> (ShowSystemNotice(text, 1, 1)).</summary>
    public void ShowBuildNotice(int message)
    {
        var shown = BuildNotice.Show(message, key => FieldAudio.Instance?.PlayUi(key), MessageBoxData.CommonByKey, SystemNoticeSink);
        if (shown == BuildNotice.Outcome.LackMeratOpen) LackMeratAskSink?.Invoke();   // CUIService::FUN_141add1f0, cubemapinformationservice_head.cpp:308-311
    }

    /// <summary>PutDownLiftableAction::vfunc_1 (@0x14095aa70) from the pc's (or ridee's) point and facing.</summary>
    public bool PollPutDown(Vec3 at, float rotZDegrees, Ms2.Ui.ICubeCells cubes) =>
        Ms2.Ui.PutDownLiftable.Poll(CubeCraft, InteractPlayerStateId(), new System.Numerics.Vector3((float)at.X, (float)at.Y, (float)at.Z),
            rotZDegrees, cubes, LiftTargets);

    /// <summary>The action key on the polled lift (LiftCubeAction::vfunc_2): a rider first sends RequestRide mode 1 with a
    /// RideOffAction(0) (SendRequestRideMode1(0): a battle or object mount refuses it with s_action_cant_ride), then
    /// Liftable (0x3C); or nothing.</summary>
    public void UseLift()
    {
        bool riding = player != null && IsInstanceValid(player) && player.Mount != null;
        var req = Liftables.Use(riding ? (rideOffForLift ??= RideOffForLift) : null);
        if (req == null) return;
        GD.Print($"live: Liftable lift {req.Name}");
        Send(req);
    }

    Func<bool> rideOffForLift;

    /// <summary>MyPC::vfunc_121's case 2 (mypc.cpp:3402-3412): a ride off answered with a RideOffActionInteract starts the timed
    /// interact the dismount was for.</summary>
    void InteractAfterRideOff(RideOffAction action)
    {
        if (action is RideOffInteract i && InteractObjects != null && player != null && IsInstanceValid(player))
            InteractObjects.EnterAfterRideOff(i.Id, i.Name, FieldPortals.ToMs2(player.GlobalPosition));
    }

    /// <summary>SendRequestRideMode1(0) before a lift: true when it was sent or there was nothing to ride off.</summary>
    bool RideOffForLift()
    {
        var ride = player?.Mount?.Data;
        var outcome = RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 0, false, new RideOffRequest(), Send);
        if (outcome == RideOff.Outcome.CantRide) SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
        GD.Print($"live: ride off before a lift: {outcome}");
        return outcome is RideOff.Outcome.Sent or RideOff.Outcome.NotRiding;
    }

    /// <summary>The casting state a skill leaves as it enters StateSkill (0x10): the interaction with an object (its cast,
    /// result or Auto-Gathering Badge respawn wait) or an npc, the reactor, the summon and the recall
    /// (<see cref="InteractKey.LeaveForSkill"/>).</summary>
    public void CancelInteractForCast() => InteractKey.LeaveForSkill(InteractObjects, InteractNpcs, reactState, summonCast, recallCast);

    /// <summary>Per-frame tick for gathering respawns and active StateInteraction cast (0 B/frame).</summary>
    public void TickInteract(Vec3 at, bool playerMoved)
    {
        InteractObjects?.Tick(at, playerMoved);
        displayRanking?.Tick();
        InteractNpcs?.Tick(at, playerMoved);
        summonCast?.Tick(playerMoved);   // StateSummon::vfunc_8, the body's move standing in for the move input
        recallCast?.Tick(playerMoved);   // StateRecall::vfunc_8, likewise
        autoInteraction?.Tick(playerMoved);   // StateAutoInteraction::vfunc_3 & vfunc_8 (stateinteractdata.cpp:727-761)
        TickRideReturn();                // MyPC::vfunc_53 (mypc.cpp:2953)
    }

    /// <summary>The field's ugc banner and prop entities (the MS2UccProp model) by position, MS2 axes.</summary>
    public readonly List<Vec3> UgcBanners = new();
    /// <summary>The last interact poll gave the key to the interact npc action (0x11).</summary>
    public bool InteractNpcPolled => npcPolled;
    /// <summary>MyPC::GetCurStateId as <see cref="OwnCurStateId"/> knows it, with the own skill state.</summary>
    public int OwnCurStateIdNow => OwnCurStateId(OwnSkillStateRunsOf?.Invoke() ?? false);

    /// <summary>FUN_14166cc80 (@0x14166cc80, the current state's m_n10) for the state <see cref="OwnCurStateIdNow"/> names: the move
    /// state's sub (<see cref="Player.MoveSubStateId"/>) when the current state is the body's move state; -1 (not known) for a state
    /// the body does not run (a call, a ride, a skill, a server state), whose sub the port does not keep.</summary>
    public int OwnCurSubStateNow
    {
        get
        {
            int state = OwnCurStateIdNow;
            return state >= 0 && state == player.MoveStateId ? player.MoveSubStateId : -1;
        }
    }

    /// <summary>Action key press on the polled interact object: only the polled action runs, and its own state gate refuses it
    /// while the other interaction's cast runs (that cast is not cancelled).</summary>
    public bool UseInteract(Vec3 at)
    {
        if (taxiPolled) { UseTaxi(); return true; }
        return InteractKey.Use(InteractObjects, InteractNpcs, npcPolled, at);
    }

    /// <summary>The client state id as far as it is known here (<see cref="InteractKey.StateId"/>): 0x26 while a pet or ride item's
    /// StateSummon casts; 0x3d while StateReact runs; 0x19 / 0x1a while an interaction's cast runs; riding 0x21; on the spawn or idle state, 1 while the body stands and 2 while it walks; a
    /// state the server set otherwise. A move the client makes on its own that is not idle or walk (jump, fall, swim, climb,
    /// ...) is -1, which the interactions refuse.</summary>
    int InteractPlayerStateId()
    {
        if (selfObject < 0 || player == null || !IsInstanceValid(player)) return -1;
        if (TaxiCalling) return TaxiStationAction.StateTaxiCall;
        if (recallCast is { IsCasting: true }) return RecallChecks.StateRecall;
        if (CashCalling) return CashCall.StateId;
        if (AutoInteracting) return AutoInteractionState.StateId;
        if (TreeWateringRuns) return TreeWateringAction.StateId;
        int move;
        if (player.Mount != null) move = 0x21;
        else
        {
            int st = Me.State;
            move = st is not (0 or 1 or 2) ? st : player.State switch
            {
                Player.MoveState.Idle => 1,
                Player.MoveState.Walk => 2,
                _ => -1,
            };
        }
        return InteractKey.StateId(InteractObjects, InteractNpcs, reactState, summonCast, move);
    }

    /// <summary>The own PC's current state id as PCBase::GetCurStateId gives it (<see cref="Ms2.Ui.OwnPcState.CurStateId"/>): the
    /// taxi call and the interaction casts as <see cref="InteractPlayerStateId"/> has them, but a move that is not idle or walk
    /// keeps its own id (jump 6, fall 5, swim 27, climb 29 ...) and the own skill state is 0x10. -1 outside the field.</summary>
    public int OwnCurStateId(bool skillStateRuns)
    {
        if (selfObject < 0 || player == null || !IsInstanceValid(player)) return -1;
        if (TaxiCalling) return TaxiStationAction.StateTaxiCall;
        if (recallCast is { IsCasting: true }) return RecallChecks.StateRecall;
        if (CashCalling) return CashCall.StateId;
        if (AutoInteracting) return AutoInteractionState.StateId;
        return InteractKey.StateId(InteractObjects, InteractNpcs, reactState,
            Ms2.Ui.OwnPcState.CurStateId(Me.State, player.Mount != null, skillStateRuns, player.MoveStateId));
    }

    /// <summary>The local pc as the cube craft reads it (<see cref="Ms2.Ui.ICubeCraftOwner"/>): the player's point or the
    /// ridee's when riding (PCBase::FUN_1416767d0), the facing (GetRideeAwareRotation), the target yaw, the state id as
    /// <see cref="InteractPlayerStateId"/> knows it, and the field's cubes. No allocation.</summary>
    sealed class CubeCraftOwner : Ms2.Ui.ICubeCraftOwner
    {
        readonly LiveSession s;
        public CubeCraftOwner(LiveSession s) { this.s = s; }

        public bool IsLocal => s.selfObject >= 0 && s.player != null && IsInstanceValid(s.player);

        public System.Numerics.Vector3 Point
        {
            get
            {
                var ridee = s.player.Mount?.Visual;
                var p = FieldPortals.ToMs2(ridee != null && IsInstanceValid(ridee) ? ridee.GlobalPosition : s.player.GlobalPosition);
                return new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z);
            }
        }

        public float RotZ => s.player.FacingRotZ;
        public float TargetYaw => s.player.TargetRotZ;
        public int StateId => s.InteractPlayerStateId();
        public Ms2.Ui.ICubeCells Cubes => s.player.Cubes;
    }

    sealed class InteractNpcHost : IInteractNpcHost
    {
        readonly LiveSession s;
        float? interactDist;
        public InteractNpcHost(LiveSession s) { this.s = s; }

        public bool HasPlayer => s.selfObject >= 0 && s.player != null && IsInstanceValid(s.player);

        public float InteractionDistance
        {
            get
            {
                if (interactDist is { } d) return d;
                float v = 0f;     // Constants InteractionDistance.Define(.., 0.0f) (unit_1402ab440_constantsblocks.cpp:774)
                try { v = FieldContents.Constants(PackSet.Shared(Settings.DataDir)).Float("InteractionDistance", 0f); } catch { }
                interactDist = v;
                return v;
            }
        }

        public Vec3 PlayerForward
        {
            get
            {
                if (s.player == null || !IsInstanceValid(s.player)) return new Vec3(0, 0, 0);
                var f = s.player.FacingDirection;      // godot (x, y, z) -> MS2 (x, -z, y), FieldPortals.ToMs2
                return new Vec3(f.X, -f.Z, f.Y);
            }
        }

        // CPvPInfo::HasPoint / GetPoint of the own PC (actionkeyobject.cpp:1667)
        public int? PvPPoint => s.OwnPvp.HasPoint ? s.OwnPvp.Point : null;
        public int PlayerStateId => s.InteractPlayerStateId();

        public void Send(Ms2.Net.Wire.IOutPacket packet)
        {
            s.Send(packet);
            s.InteractSends++;
            GD.Print($"live: interact npc send {packet}");
        }

        public bool StartCasting(ICastingEventListener listener, int durationMs, bool showBar)
        {
            if (s.CastingBar == null) return false;
            s.CastingBar.StartCastingText(listener, "", durationMs, showTime: false, activeBar: showBar, endText: "");
            return true;
        }

        public long NowMs => (long)Time.GetTicksMsec();

        public void CancelCasting() => s.CastingBar?.Cancel();

        public void PlayPlayerAnim(string animName, bool loop)
        {
            if (s.player != null && IsInstanceValid(s.player)) s.player.StartInteractAnim(animName, loop);
        }

        public void StopPlayerInteractAnim()
        {
            if (s.player != null && IsInstanceValid(s.player)) s.player.StopInteractAnim();
        }
    }

    sealed class InteractHost : IInteractHost
    {
        readonly LiveSession s;
        readonly int fieldId;
        Dictionary<string, string> actionNames, noticeTexts;
        float? masteryDist;

        public InteractHost(LiveSession s, int fieldId) { this.s = s; this.fieldId = fieldId; }
        static PackSet Packs => PackSet.Shared(Settings.DataDir);
        static GameStrings Strings => new(Packs, GameOptions.StringLanguage);

        public bool HasPlayer => s.selfObject >= 0 && s.player != null && IsInstanceValid(s.player);
        /// <summary>CGuideManager::IsRestricted(ActionInteraction); no limit before the guide is made.</summary>
        public bool IsRestricted(int kind) => s.guide != null && s.guide.IsRestricted((Ms2.Ui.Guide.GuideLimit)kind);
        public int FieldId => fieldId;
        /// <summary>The ServerEnter channel.</summary>
        public ushort Channel => (ushort)(s.entry?.Enter?.Channel ?? 0);
        public long NowMs => (long)Time.GetTicksMsec();
        public bool PlayerRiding => s.player != null && IsInstanceValid(s.player) && s.player.Mount != null;
        public bool RideOffForInteract(int rowId, string name)
        {
            var ride = s.player?.Mount?.Data;
            var outcome = RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 0, false,
                new RideOffSkillRequest(new RideOffInteract(0, rowId, name)), s.Send);
            if (outcome == RideOff.Outcome.CantRide) s.SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
            return outcome == RideOff.Outcome.Sent;
        }
        public int LocalObjectId => s.selfObject;
        public bool ItemExists(int itemId) => s.ItemExists?.Invoke(itemId) ?? true;

        public int PlayerStateId => s.InteractPlayerStateId();

        public bool IsInteractObjectShutdown(int fieldId, int rowId) => s.InteractShutdowns.IsShutdown(fieldId, rowId);

        // MyPC::FUN_14152e0c0 (mypc.cpp:3641), before an instant interaction's request (actionkeyobject.cpp:1597)
        public void FlushPlayerState()
        {
            if (s.player != null && IsInstanceValid(s.player)) s.player.FlushStateSync();
        }

        public float MasteryInteractionDistance
        {
            get
            {
                if (masteryDist is { } d) return d;
                float v = 300f;
                try { v = FieldContents.Constants(Packs).Float("MasteryObjectInteractionDistance", 300f); } catch { }
                masteryDist = v;
                return v;
            }
        }

        public QuestMaskTable.QuestStatus QuestStatusOf(int questId) => s.QuestStatusOf(questId);

        /// <summary>CInteractObject::CheckItemRequirement (interactobject.cpp:515-533): rank 0 is the item's own rank
        /// (GetItemRank); the first bag item of that code and rarity (Unk_Inventory::FUN_140a5e5c0, inventory.cpp:671) must
        /// hold the consume count. The find skips an item the character cannot use (PC::CanUseItem, inventory.cpp:685).</summary>
        public bool HasRequiredItem(uint code, int rank, uint consume)
        {
            if (code == 0) return true;
            int rarity = rank != 0 ? rank : s.ItemRank?.Invoke((int)code) ?? 0;
            return s.FirstItemByIdAndRarity((int)code, rarity) is { } it && (uint)it.Amount >= consume;
        }

        /// <summary>AdditionalCliList::FUN_140970020(id, level, 0, 1) on the local player's buff list (interactobject.cpp:586): an
        /// enabled effect of the id (and level, unless 0).</summary>
        public bool HasAdditionalEffect(uint effectId, ushort level) => s.OwnBuffList?.Has(effectId, level, 0, 1) ?? false;
        public string AdditionalEffectName(uint effectId, ushort level)
        {
            try { return GameTables.Shared(Packs, GameOptions.StringLanguage).AdditionalDescription(effectId, level, "name") ?? ""; }
            catch { return ""; }
        }

        public bool IsPartyLeader => s.Me.User != null && s.Party.IsLeader(s.Me.User.CharacterId);
        public int MasteryGrade(int masteryType) => s.MasteryGradeOf(masteryType);
        public bool HasHomeInteractPrivilege(int rowId)
        {
            // CHomePrivilege::FUN_14050d890 (homeprivilege.cpp:87-109): the own house is on this field, and the UGC group lists the row
            if (s.Home.HasNoHome) return false;
            var info = s.Home.Info;
            return info.Field20 == fieldId && s.UgcMaps().HasInteractPrivilege(info.Field20, info.Field24, rowId);
        }
        public int OwnPvpPoint => s.OwnPvp.Point;
        public bool CanGatherRecipe(int recipeId) => s.CanGatherRecipeOf(recipeId);
        /// <summary>FUN_140b6d470(recipe) == 0 (FUN_141402c90), from the mastery dialog's CraftBlocked.</summary>
        public bool CanShowGatheringEffect(int recipeId) => !LiveMasteryMarks.Insufficient(recipeId);
        public bool HasAutoGatherBadge => s.HasOwnGem(GemEquip.AutoMasteryType);
        public int GatheringLimitState(int recipeId, IReadOnlyDictionary<int, int> gathered) =>
            s.MasteryRecipesNow.LimitState(recipeId, gathered);

        public void Send(Ms2.Net.Wire.IOutPacket packet)
        {
            s.Send(packet);
            s.InteractSends++;
            GD.Print($"live: interact send {packet}");
        }

        public string Common(int id) => CommonStringIds.Key(id) is { } k ? MessageBoxData.CommonByKey(k) ?? "" : "";
        public string CommonByKey(string key) => MessageBoxData.CommonByKey(key) ?? "";

        public string ItemName(uint itemCode)
        {
            try { return GameTables.Shared(Packs, GameOptions.StringLanguage).ItemName((int)itemCode) is { Length: > 0 } n ? n : itemCode.ToString(); }
            catch { return itemCode.ToString(); }
        }

        public string InteractActionName(int rowId)
        {
            try { actionNames ??= Strings.Table("stringinteractobjectaction", "name"); } catch { actionNames = new(); }
            return actionNames.TryGetValue(rowId.ToString(), out var n) ? n : "";
        }

        public string InteractNoticeText(int nameId)
        {
            try { noticeTexts ??= Strings.Table("stringinteractobjectnotice", "name"); } catch { noticeTexts = new(); }
            return noticeTexts.TryGetValue(nameId.ToString(), out var n) ? n : "";
        }

        /// <summary>CMasteryTable::TypeName (@0x14066bdd0, masterytable.cpp:632).</summary>
        public string MasteryTypeName(int type) => Ms2.Ui.Items.MasteryRecipeTable.TypeName(type, CommonByKey);
        /// <summary>CMasteryTable::GradeName (@0x14066c690, :694): the value is the grade (interactobject.cpp, actionkeyobject.cpp:1580).</summary>
        public string MasteryGradeName(int type, int value) => Ms2.Ui.Items.MasteryRecipeTable.GradeName(value, CommonByKey);

        public void SystemNotice(string text, int style = 1)
        {
            if (string.IsNullOrEmpty(text)) return;
            GD.Print($"live: interact notice (style {style}) '{text}'");
            // scenestategame.cpp:6260 (telescope 0x897 -> type 3 Info), :6477 (SSG_INTERACT_NOTICE -> type 10 Interact)
            s.EmitSystemNotice(text, style);
        }

        public void ChatNotice(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            GD.Print($"live: interact chat notice '{text}'");
            if (s.ChatNoticeSink != null) s.ChatNoticeSink(text);
            else s.SystemNoticeSink?.Invoke(text);
        }

        public bool StartCasting(ICastingEventListener listener, string text, int durationMs)
        {
            if (s.CastingBar == null) return false;
            s.CastingBar.StartCastingText(listener, text ?? "", durationMs, showTime: false, activeBar: true, endText: "");
            return true;
        }

        public void CancelCasting() => s.CastingBar?.Cancel();

        public void PlayPlayerAnim(string animName, bool loop)
        {
            if (s.player != null && IsInstanceValid(s.player)) s.player.StartInteractAnim(animName, loop);
        }

        public void StopPlayerInteractAnim()
        {
            if (s.player != null && IsInstanceValid(s.player)) s.player.StopInteractAnim();
        }

        public void OnObjectStateChanged(LiveInteractObject obj) { s.InteractStateDrawn?.Invoke(obj); s.InteractChanged?.Invoke(obj); }

        public void OnObjectRemoved(LiveInteractObject obj) { s.InteractRemoved?.Invoke(obj); s.InteractGone?.Invoke(obj); }

        public void OnObjectSuccessEffect(LiveInteractObject obj, string effectAsset) => s.InteractEffect?.Invoke(obj, effectAsset, true);

        public void OnObjectRemoveEffect(LiveInteractObject obj, string effect) => s.InteractEffect?.Invoke(obj, effect, false);

        public void OnStateEffectChanged(LiveInteractObject obj, string effect) => s.InteractStateEffect?.Invoke(obj, effect);
        public void OnReactionEffect(LiveInteractObject at, string effect, bool on) => s.InteractReactionEffect?.Invoke(at, effect, on);
        public void OnReactObjectAni(LiveInteractObject obj, string ani) => s.InteractReactObjectAni?.Invoke(obj, ani);
        public void OnHighlightChanged(LiveInteractObject obj, bool on) => s.InteractHighlight?.Invoke(obj, on);
        public void HideFlagTooltip() => s.InteractFlagTooltipHide?.Invoke();
        public void ShowFlagTooltip(string name) => s.InteractFlagTooltipShow?.Invoke(name);

        public int OnOpenUiDialog(string swf, string value)
        {
            int id = s.InteractUiDialog?.Invoke(swf, value) ?? 0;
            if (LiveCheck) GD.Print($"live: interact open UI '{swf}' value '{value}': dialog 0x{id:x}");
            return id;
        }

        public bool IsDialogClosed(int dialogId) => s.InteractUiDialogClosed?.Invoke(dialogId) ?? true;

        public void CloseDialog(int dialogId) => s.InteractUiDialogClose?.Invoke(dialogId);

        public void OnGuideTrigger(int triggerType, int rowId) => s.guide?.AddTrigger((Ms2.Ui.Guide.GuideTrigger)triggerType, rowId);

        public void StillOpen(string what) => GD.Print($"live: STILL-OPEN {what}; nothing sent");
        public void OpenGuildPosterUpload(string name, int housePosterId)
        {
            if (LiveCheck) GD.Print($"live: guild poster '{name}' upload, poster {housePosterId}");
            s.GuildPosterUpload?.Invoke(name, housePosterId);
        }
        public bool HoldOtherPcWeapon(int pcId, int weaponId) => s.remote != null && s.remote.HoldWeapon(pcId, weaponId);

        // ---- the telescope (CInteractTelescopeObject) ------------------------------------------------------------------------

        Field TriggerField => s.triggerField != null && IsInstanceValid(s.triggerField) ? s.triggerField : null;
        float? telescopeDist;

        /// <summary>The own pc's field position (PCBase::FUN_1416767d0).</summary>
        public Vec3 PlayerPosition => HasPlayer ? FieldPortals.ToMs2(s.player.GlobalPosition) : default;
        public float TelescopeFindDistance
        {
            get
            {
                if (telescopeDist is { } d) return d;
                float v = LiveInteractObjects.DefaultTelescopeFindDistance;
                try { v = FieldContents.Constants(Packs).Float("TelescopeFindDistance", v); } catch { }
                telescopeDist = v;
                return v;
            }
        }
        /// <summary>CTriggerService::QueueCameraSteps(ids, 0) on the field's trigger objects; nothing before the field is built.</summary>
        public void QueueCameraSteps(IReadOnlyList<int> ids) => TriggerField?.Triggers?.QueueCameraSteps(ids, false);
        /// <summary>CTriggerService::FUN_141863460(0.0f) (<see cref="World.FieldTriggers.ResetCamera"/>).</summary>
        public void ResetTriggerCamera() => TriggerField?.Triggers?.ResetCamera(0f);
        public void PlaySystemSound(string name) => FieldAudio.Instance?.PlayUi(name);
        /// <summary>GFxSceneService::SetSubScene: the cinematic sub scene is the cut scene cinematic pane's (its key group).</summary>
        public void SetSubScene(int id) => s.Cinematic.SetSubScene(id);
        /// <summary>FindCutSceneCinematic(0x4e52): the session's pane model; the HUD makes its movie when the sub scene is entered.</summary>
        public Ms2.Ui.Hud.CutSceneCinematic Cinematic => s.Cinematic;
        /// <summary>GetGamepadState(CGameOption) != 0 (interactobject.cpp:981): the game pad option.</summary>
        public bool GamepadActive => Ms2.Ui.KeyTable.GamepadInUse;
        /// <summary>CKeyTable::GetActionKeyName(action, kind) of the game's key table (interactobject.cpp:982).</summary>
        public string ActionKeyName(int action, int kind) => Ms2.Ui.KeyTable.Game?.GetActionKeyName(action, kind) ?? "";
        public void SetFogRange(bool on, float near, float far, uint color) => TriggerField?.SetFogRange(on, near, far, color);
        public void SetFogEffect(bool on, uint color, float upper, float lower, float percentage) =>
            TriggerField?.SetFogEffect(on, color, upper, lower, percentage);
        /// <summary>The fog the field's load applied (<see cref="Field.LoadedFog"/>).</summary>
        public FieldFog FieldFog => TriggerField?.LoadedFog;
    }
}
