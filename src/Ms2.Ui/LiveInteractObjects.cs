using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// What the live interact objects read from the game and how they answer: the local player's state, quest / inventory /
/// mastery checks, string tables, casting bar, animation playback and packet sink.
/// </summary>
public interface IInteractHost
{
    bool HasPlayer { get; }
    /// <summary>CGuideManager::IsLimitActive (IsRestricted, kind 3 = ActionInteraction).</summary>
    bool IsRestricted(int kind);
    int FieldId { get; }
    ushort Channel { get; }
    /// <summary>GetTickCountMs2 (ms clock for gathering respawn ticks).</summary>
    long NowMs { get; }
    /// <summary>MyPC::GetCurStateId(): the local player's client state id (1 idle, 2 walk, 0x10 skill, 0x21 riding, ...),
    /// or -1 for a state the host cannot name (refused by <see cref="LiveInteractObjects.StateAllowsInteraction"/>).</summary>
    int PlayerStateId { get; }
    /// <summary>MyPC::GetRidee() != null (actionkeyobject.cpp:1576).</summary>
    bool PlayerRiding { get; }
    /// <summary>SendRequestRideMode1(RideOffActionInteract(0) with the object's row id and name) (actionkeyobject.cpp:1577-1581):
    /// a battle or object mount refuses with the s_action_cant_ride notice. True when the request was sent.</summary>
    bool RideOffForInteract(int rowId, string name);
    /// <summary>The local pc's object id (the own FieldAddUser object), -1 before it is added.</summary>
    int LocalObjectId { get; }
    /// <summary>CItem::FUN_140523c40(itemId, 1, 0) succeeds: the item id is in the item data (pc.cpp:3439).</summary>
    bool ItemExists(int itemId);
    /// <summary>CGameEventValueManager::ShutdownInteractObjectId()->IsShutdown(fieldId, rowId) (interactobject.cpp:401).</summary>
    bool IsInteractObjectShutdown(int fieldId, int rowId);
    /// <summary>MyPC::FUN_14152e0c0 (mypc.cpp:3641): the ride's or the state controller's update before an instant interact
    /// (actionkeyobject.cpp:1597).</summary>
    void FlushPlayerState();
    /// <summary>Client::Constants::MasteryObjectInteractionDistance (actionkeyobject.cpp:2483, stateinteractdata.cpp:283).</summary>
    float MasteryInteractionDistance { get; }

    QuestMaskTable.QuestStatus QuestStatusOf(int questId);
    /// <summary>CInteractObject::CheckItemRequirement (@0x1413fde40, interactobject.cpp:515-533).</summary>
    bool HasRequiredItem(uint code, int rank, uint consume);
    /// <summary>CInteractObject::HasAnyRequiredItem (@0x1413fe220, interactobject.cpp:575-593): additional effect active.</summary>
    bool HasAdditionalEffect(uint effectId, ushort level);
    /// <summary>CStringTable::FUN_141812290(id, level, "name"): the additional effect's name (actionkeyobject.cpp:1551-1555).</summary>
    string AdditionalEffectName(uint effectId, ushort level);
    /// <summary>CPartyManager::IsLocalPlayerLeader (actionkeyobject.cpp:1560).</summary>
    bool IsPartyLeader { get; }
    /// <summary>PC::GetMasteryGrade(type) (interactobject.cpp:508).</summary>
    int MasteryGrade(int masteryType);
    /// <summary>MyPC::GetHomePrivilege()->FUN_14050d890(rowId) (@0x14050d890, homeprivilege.cpp:87-109): the own house is on this field
    /// and its UGC group lists the interact object row in privilegeInteract.</summary>
    bool HasHomeInteractPrivilege(int rowId);
    /// <summary>PC::GetPvPInfo()->GetPoint() of the local player (@0x140743710, interactobject.cpp:567-571).</summary>
    int OwnPvpPoint { get; }
    /// <summary>CInteractGatheringObject::vfunc_7 (@0x141402940, interactobject.cpp:1521-1530): recipe mastery & limit checks.</summary>
    bool CanGatherRecipe(int recipeId);
    /// <summary>CInteractGatheringObject::FUN_141402c90 (interactobject.cpp:1569-1572): the mastery manager's
    /// FUN_140b6d470(recipe) is 0 (a local player, and the recipe's mastery, quest, meso and items all met, or no such
    /// recipe). vfunc_13 (@0x1414028c0, :1504-1509) shows the state effect only then.</summary>
    bool CanShowGatheringEffect(int recipeId) => false;
    /// <summary>PCGemEquip::FUN_141270740(9) != 0 (stateinteractdata.cpp:549; GMS2 @0x140c6fb37): the local PC wears a
    /// usable Auto-Gathering Badge (GEM_AUTOMASTERY, slot 9).</summary>
    bool HasAutoGatherBadge => false;
    /// <summary>CMasteryTable::LimitState(recipeId) (masterytable.cpp:613, CInteractGatheringObject::vfunc_16
    /// @0x141402ad0, interactobject.cpp:1539): 0 high, 1 normal, 2 low, 3 none (daily gather limit reached).</summary>
    int GatheringLimitState(int recipeId, IReadOnlyDictionary<int, int> gathered) => 3;

    void Send(IOutPacket packet);
    string Common(int id);
    string CommonByKey(string key);
    /// <summary>CStringTable::FUN_141811980(1, itemCode): item name.</summary>
    string ItemName(uint itemCode);
    /// <summary>CStringTable::FUN_141811980(0xb, rowId): stringInteractObjectAction.</summary>
    string InteractActionName(int rowId);
    /// <summary>CStringTable::FUN_141811980(0x2b, nameId): stringInteractObjectNotice.</summary>
    string InteractNoticeText(int nameId);
    string MasteryTypeName(int type);
    string MasteryGradeName(int type, int value);

    /// <summary>ShowSystemNotice(text, style, 1).</summary>
    void SystemNotice(string text, int style = 1);
    /// <summary>FUN_1412751b0(text, 0x14): chat system message for cross-channel/field interact notices.</summary>
    void ChatNotice(string text);

    /// <summary>UICastingBar::StartCasting (stateinteractdata.cpp:294-296). False when there is no casting bar; the cast
    /// time then runs on <see cref="NowMs"/>.</summary>
    bool StartCasting(ICastingEventListener listener, string text, int durationMs);
    /// <summary>UICastingBar::FUN_1418e1390 (stateinteractdata.cpp:346-348).</summary>
    void CancelCasting();

    /// <summary>StateInteraction::FUN_1417d25e0 / vfunc_4 0x8b / 0x8c: play gather/use animation on MyPC.</summary>
    void PlayPlayerAnim(string animName, bool loop);
    void StopPlayerInteractAnim();

    /// <summary>CInteractMeshObject::vfunc_3 (@0x1413fef20): object state changed (visibility / asset / collision).</summary>
    void OnObjectStateChanged(LiveInteractObject obj);
    /// <summary>WorldService::FUN_141bc5d60 (@0x141bc5d60, worldservice_1.cpp:4511-4522): the object leaves the field's maps and its
    /// entity is destroyed (CMainSystem::DestroyEntityById); its release runs ~CInteractObject (interactobject.cpp:344-351:
    /// ClearStateEffect, the success particle removed) and ~CInteractMeshObject (ReleaseActor, the box).</summary>
    void OnObjectRemoved(LiveInteractObject obj) { }
    /// <summary>ShowStateEffect / ClearStateEffect from <see cref="LiveInteractObjects.RefreshStateEffects"/>: the object's
    /// state effect is replaced by <paramref name="effect"/> (empty: removed). Only the effect; the asset and the box stay.</summary>
    void OnStateEffectChanged(LiveInteractObject obj, string effect) { }
    /// <summary>CInteractObject::SetVisible (@0x1413fdca0, interactobject.cpp:485-494): the action key's pick gained or lost
    /// its highlight, SetEntityHighlight(entity id, on, colour 1, false) (util.cpp:1426-1435). Called only on a change.</summary>
    void OnHighlightChanged(LiveInteractObject obj, bool on) { }
    /// <summary>UIGuildFlagTooltip::HideTooltip (Unk_GetUI(0x4ea8)) in InteractAction::vfunc_1 (@0x140958120,
    /// actionkeyobject.cpp:1460-1464): the previous pick is no longer the one found, before it loses its highlight.</summary>
    void HideFlagTooltip() { }
    /// <summary>UIGuildFlagTooltip::ShowTooltip(name) in InteractAction::vfunc_1 (actionkeyobject.cpp:1467-1472): the pick
    /// <paramref name="name"/> (the object's GetName), after it gained its highlight.</summary>
    void ShowFlagTooltip(string name) { }
    /// <summary>SSG_INTERACT_REMOVE's effect (scenestategame.cpp:6415-6426): CEffectService::InsertEffect, one-shot, at the
    /// object's position with no rotation, object kind 0, before the object is removed.</summary>
    void OnObjectRemoveEffect(LiveInteractObject obj, string effect) { }
    /// <summary>StateInteraction::CreateReactionEffect (@0x1417d22f0, stateinteractdata.cpp:488-515): the row's interaction effect
    /// is spawned at <paramref name="at"/> (the nearest reactable object) plus 1 z with its rotation, scale 1, object kind 0, and
    /// kept as the state's m_nEffect; <paramref name="on"/> false is the state's end (vfunc_5, :342-345: FUN_1411a6060 stops it).</summary>
    void OnReactionEffect(LiveInteractObject at, string effect, bool on) { }
    /// <summary>CInteractMeshObject::PlayReactAni (@0x1413ff840, interactobject.cpp:936-937): the row's reactObjectAni through
    /// FUN_1413ff690 (:909-921): an MS2InteractMesh entity's NifAsset becomes the asset, an MS2InteractActor plays it once.</summary>
    void OnReactObjectAni(LiveInteractObject obj, string ani) { }
    /// <summary>CInteractObject::vfunc_12 (@0x1413fe5d0): success particle effect at object pose.</summary>
    void OnObjectSuccessEffect(LiveInteractObject obj, string effectAsset);
    /// <summary>CInteractUIObject::vfunc_2 (@0x141400260, interactobject.cpp:1045-1056): the dialog the swf name finds
    /// (UISwfEntityManager::GetUISwfEntity, the name trimmed and its type name compared without case), given the value when
    /// it is not empty (UIDialog::FUN_1419265e0, m_170) and opened (CUIService::OpenDialog). Its ui class id, or 0 when no
    /// dialog is found (nothing opens).</summary>
    int OnOpenUiDialog(string swf, string value);
    /// <summary>CUIService::IsDialogClosed(id).</summary>
    bool IsDialogClosed(int dialogId) => true;
    /// <summary>CUIService::CloseDialog(id).</summary>
    void CloseDialog(int dialogId) { }
    /// <summary>CGuideManager::AddTrigger(9, rowId, 0) (stateinteractdata.cpp:484).</summary>
    void OnGuideTrigger(int triggerType, int rowId);
    void StillOpen(string what);
    /// <summary>CUgcManager::OpenGuildPosterUpload(object name, house poster id) (@0x141880230).</summary>
    void OpenGuildPosterUpload(string name, int housePosterId) { }
    /// <summary>SSG_INTERACT_WEAPON for another pc (scenestategame.cpp:6482-6490): FindPCById(pcId), then
    /// PC::FUN_14165f1f0(weaponId, 1) on it. False when the field shows no such pc or the item cannot be made.</summary>
    bool HoldOtherPcWeapon(int pcId, int weaponId) => false;

    // ---- the telescope (CInteractTelescopeObject, interactobject.cpp:955-1028) --------------------------------------------

    /// <summary>PCBase::FUN_1416767d0: the local pc's position, where FindTelescopeEntity searches from (mypc.cpp:3030).</summary>
    Vec3 PlayerPosition => default;
    /// <summary>Client::Constants TelescopeFindDistance (clientconstants +0x26b0, Define default 300:
    /// unit_1402ab440_constantsblocks.cpp:839).</summary>
    float TelescopeFindDistance => LiveInteractObjects.DefaultTelescopeFindDistance;
    /// <summary>CTriggerService::QueueCameraSteps(ids, 0) (@0x141863340, mypc.cpp:3057).</summary>
    void QueueCameraSteps(IReadOnlyList<int> ids) { }
    /// <summary>CTriggerService::FUN_141863460(0.0f): the trigger camera back to the follow mode at once (interactobject.cpp:1014).</summary>
    void ResetTriggerCamera() { }
    /// <summary>PlaySystemSound(name, "") (interactobject.cpp:974).</summary>
    void PlaySystemSound(string name) { }
    /// <summary>GFxSceneService::SetSubScene (interactobject.cpp:975, :1015).</summary>
    void SetSubScene(int id) { }
    /// <summary>FindCutSceneCinematic(0x4e52): the cut scene cinematic pane; null when there is none.</summary>
    CutSceneCinematic Cinematic => null;
    /// <summary>GetGamepadState(CGameOption) != 0 (interactobject.cpp:981).</summary>
    bool GamepadActive => false;
    /// <summary>CKeyTable::GetActionKeyName(action, kind) (interactobject.cpp:982).</summary>
    string ActionKeyName(int action, int kind) => "";
    /// <summary>ApplyEffect::SetFogRange (@0x1409a4450, applyeffect.cpp:586-622): the depth fog on or off, its near and far, and
    /// its colour as 0xAARRGGBB.</summary>
    void SetFogRange(bool on, float near, float far, uint color) { }
    /// <summary>ApplyEffect::SetFogEffect (@0x1409a46a0, applyeffect.cpp:625): the height fog on or off, its colour (0xAARRGGBB),
    /// upper and lower heights and percentage.</summary>
    void SetFogEffect(bool on, uint color, float upper, float lower, float percentage) { }
    /// <summary>WorldService::GetFieldData's mapxblock fog (CFieldDataCli::LoadXBlock, fielddatacli.cpp:389-430); null
    /// without field data (OnCutSceneSkip then leaves the fog, interactobject.cpp:1017).</summary>
    FieldFog FieldFog => null;
}

/// <summary>
/// One field interact object (CInteractObject and its subclasses, interactobject.cpp).
/// </summary>
public sealed class LiveInteractObject
{
    /// <summary>Lowercase entity UUID (FUN_141b70dd0 + ToLower, interactobject.cpp:365-366) or the spawned packet name as sent.</summary>
    public string Name = "";
    public int RowId;
    /// <summary>vfunc_5(): 1 Mesh, 2 Telescope, 3 UI, 4 Web, 5 DisplayImage, 6 Gathering, 7 GuildPoster, 8 BillBoard, 9 WatchTower.</summary>
    public byte Kind;
    /// <summary>The nKind a server's add sent (0 for a field object). A gathering add sent with nKind 1 is kept as kind 6
    /// (<see cref="Kind"/>) and still takes that server's later packets of its own kind (<see cref="LiveInteractObjects"/>
    /// KindMatches), part of the same deliberate deviation as the add.</summary>
    public byte WireKind;
    /// <summary>CInteractGatheringObject::vfunc_1 (@0x141402430, interactobject.cpp:1443) registers every gathering object it makes
    /// with UIMasteryObjectMark (AddNodeMark): the field load's ones as much as the added ones.</summary>
    public bool HasMasteryMark => Kind == InteractObjectMessage.KindGathering;
    /// <summary>m_nState: 0 normal, 1 reactable, 2 hidden.</summary>
    public byte State;
    public Vec3 Position, Rotation;
    public float Scale = 1f;
    public string Model = "", Anim = "", AssetA = "", AssetB = "";
    /// <summary>CInteractMeshObject::m_nAssetType (@0x1413febf0, interactobject.cpp:752-777): 1 for an MS2InteractMesh entity
    /// (<see cref="AssetA"/> and <see cref="AssetB"/> are NifAsset urns, set on NifAsset 0x770e5fc6), 2 for an MS2InteractActor
    /// (they are sequence names, played on the actor), 0 for the kinds that are not mesh objects (telescope, UI, web, display
    /// image, guild poster).</summary>
    public byte AssetType;
    /// <summary>For an MS2InteractMesh object (<see cref="AssetType"/> 1): the entity's NifAsset is <see cref="AssetB"/> (set by
    /// <see cref="LiveInteractObjects.ApplyMeshAsset"/>), so its reactable model draws in place of its own. False at the load,
    /// where NifAsset is the entity's own asset A.</summary>
    public bool ShowsAssetB;
    public long BoardOwner;
    public string BoardText = "";
    /// <summary>CInteractGatheringObject::m_nRespawnTick (ms timestamp, 0 when not cooling down).</summary>
    public long RespawnTickMs;
    public bool Spawned;
    public bool Highlighted;
    /// <summary>CInteractObject::m_nShownState: the state whose effect is up (3: none, ClearStateEffect).</summary>
    public byte ShownState = 3;
    /// <summary>CInteractUIObject::m_nDialogId: the ui class id of the dialog its message opened (0: none).</summary>
    public int DialogId;
    /// <summary>CInteractWatchTowerObject::m_bNear: the local player is within 2000 of a watch tower (x and y only), set by
    /// <see cref="LiveInteractObjects.Tick"/>; false at the register (vfunc_1, @0x141403470, interactobject.cpp:1700-1706).</summary>
    public bool Near;
    public FieldEntity Entity;
    public InteractObjectRow Row;
    /// <summary>CInteractTelescopeObject::m_bActive (+0xb0): the telescope's view is on (vfunc_2) until its skip
    /// (OnCutSceneSkip).</summary>
    public bool TelescopeActive;
    /// <summary>The telescope entity the last use found (MyPC::FUN_141529900), whose CameraIDs and fog the view takes; null when
    /// none was. The client keeps it in m_ent, the object's own entity (interactobject.cpp:969).</summary>
    public FieldEntity TelescopeEntity;
    /// <summary>The object's NotifyCutSceneCinematicSkip registration (interactobject.cpp:985), null when not registered.</summary>
    internal Action TelescopeSkip;
    InteractDisplayImage display;
    /// <summary>A display image's (kind 5, CInteractDisplayImage) ranking fields; null for the other kinds.</summary>
    public InteractDisplayImage Display => Kind == InteractObjectMessage.KindDisplayImage ? display ??= new InteractDisplayImage() : null;
    /// <summary>The row's displayURL type (m_spRow->m_displayUrl.m_nType), 0 without a row.</summary>
    public int DisplayUrlType => Row?.DisplayUrlType ?? 0;
}

/// <summary>
/// The field's interact objects (WorldService m_678, worldservice_1.cpp:6871-6912), the RecvOp::InteractObject (0x63)
/// handler (CSceneStateGame::OnInteractObject @0x14172d0f0, scenestategame.cpp:6218-6494), the action-key picker
/// (InteractAction @actionkeyobject.cpp:1456-1616, GatheringAction :2467-2543, WorldService::FUN_141bc6090
/// @worldservice_1.cpp:4546-4578) and StateInteraction (@stateinteractdata.cpp:244-541).
/// <para>
/// Per-frame polling (<see cref="Poll"/> and <see cref="Tick"/>) uses indexed loops and reused lists with zero managed
/// allocations.
/// </para>
/// <para>
/// STILL-OPEN: ShutdownInteractObjectId event gate, CInteractMeshObject dynamic PhysX box toggle / NIF asset swap,
/// CInteractBillBoardObject owner dialog check, RideOffActionInteract dismount-then-interact, and OnInteractObject
/// mode 15 (field weapon equip PC::FUN_14165f1f0), and the react animation's asset type 1 case for a URN that is neither the mesh's asset A
/// nor asset B (CInteractMeshObject::PlayReactAni, interactobject.cpp:909-937).
/// </para>
/// </summary>
public sealed class LiveInteractObjects : ICastingEventListener
{
    readonly IInteractHost host;
    readonly InteractObjectTable table;
    readonly Random rng;
    readonly Dictionary<string, LiveInteractObject> byName = new(StringComparer.OrdinalIgnoreCase);
    readonly List<LiveInteractObject> list = new();
    readonly List<InteractObjectMessage> pending = new();
    readonly HashSet<int> collectedIds;                          // DAT_143ab3128 (telescope / collection first use); the character's, over the fields
    readonly List<FieldEntity> telescopes = new();               // WorldService m_208's MS2Telescope tag (0x62f7a42c)
    readonly Dictionary<int, int> gatherCounts;                  // g_143ab3150 (recipe -> gathered count)
    // reused buffers for zero-allocation Poll / Tick / gathering sends
    readonly List<LiveInteractObject> gatherInRange = new();
    readonly List<LiveInteractObject> activeGatherTargets = new();
    readonly Func<int, QuestMaskTable.QuestStatus> questLookup;
    /// <summary>StateInteraction::m_nEffect is up (<see cref="CreateReactionEffect"/>).</summary>
    bool reactionUp;

    /// <summary>StateInteraction m_n10 sub-states (stateinteractdata.cpp:257-426).</summary>
    public const int SubInteractReact = 0x8a, SubInteractSuccess = 0x8b, SubInteractFail = 0x8c, SubInteractWait = 0x8d;

    /// <summary>CGameEventValueManager's MasteryReduce (the game event list's), for the gathering cast time and caption; the
    /// session sets its own, kept across fields.</summary>
    public MasteryReduceRule MasteryReduce = new();

    /// <summary>GMS2 sends single-name InteractObject packets (u8 0x0b/0x0c, str name; CInteractObject::vfunc_8 @0x140ab1ad0,
    /// CInteractGatheringObject::vfunc_8 @0x140ab2890, CInteractObject::vfunc_10 @0x140ab1bb0): StateInteraction::Enter
    /// (@0x140c6e910) sends 0x0b for the targeted node only, and StateInteraction::Complete (@0x140c6f370, loop
    /// @0x140c6f400..0x140c6f4e7) sends one 0x0c packet per usable gathering node in reach. False on KMS (counted batches).</summary>
    public bool SingleNameInteract;

    LiveInteractObject polled, gatherPick, interactPick, boardPick;
    bool polledGathering;
    // StateInteraction (0x19) active cast and result/wait state (StateInteractData m_strObjectId / m_nFlag)
    LiveInteractObject castingTarget;
    bool castingFinished;
    /// <summary>The cast's end on <see cref="IInteractHost.NowMs"/> when no casting bar runs it; 0 otherwise.</summary>
    long castEndMs;
    bool castingActive;
    string ownObjectName = "";
    bool ownAutoFlag;

    public LiveInteractObjects(IInteractHost host, InteractObjectTable table, int seed = 0,
        Dictionary<int, int> sharedGatherCounts = null, HashSet<int> sharedCollectedIds = null)
    {
        this.host = host;
        this.table = table;
        rng = new Random(seed);
        questLookup = host.QuestStatusOf;
        gatherCounts = sharedGatherCounts ?? new();
        collectedIds = sharedCollectedIds ?? new();
    }

    /// <summary>A telescope was used for the first time (its interact row id): the minimap's EnableTelescopeFrame (scenestategame.cpp:6256-6258).</summary>
    public Action<int> TelescopeFound;

    /// <summary>The system sound of a telescope's first use (scenestategame.cpp:1210, played at :6260).</summary>
    public const string TelescopeFoundSound = "Telescope_Find";

    public bool Attached { get; private set; }
    public IReadOnlyList<LiveInteractObject> All => list;
    /// <summary>Counts every add to and removal from <see cref="All"/>, so a per-frame reader can skip an unchanged list.</summary>
    public int Version { get; private set; }
    public LiveInteractObject Current => polled;
    public bool IsGatheringCurrent => polledGathering;

    /// <summary>
    /// CSmartPushAutoInteractObject::vfunc_6 + FUN_140dd3dd0 (@0x140dd3cb0 / @0x140dd3dd0, smartpush.cpp:1209-1255):
    /// returns the recipe id of the first category-6 (gathering) object whose recipe mastery type matches
    /// <paramref name="masteryKind"/> and whose 3D distance to <paramref name="playerPos"/> is &lt;= InteractionDistance.
    /// When <paramref name="checkEffect"/> is true (vfunc_6), gates on CInteractGatheringObject::FUN_141402c90
    /// (CanShowGatheringEffect); when false (vfunc_14, smartpush.cpp:1224-1255), returns the recipe without that filter.
    /// Zero allocations.
    /// </summary>
    public int FindNearbyGatheringRecipe(Vec3 playerPos, int masteryKind, Func<int, int> recipeTypeOf, bool checkEffect = true)
    {
        if (recipeTypeOf == null || masteryKind <= 0) return 0;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o.Kind != InteractObjectMessage.KindGathering || o.Row == null) continue;
            int recipeId = o.Row.GatheringRecipeId;
            if (recipeId == 0 || recipeTypeOf(recipeId) != masteryKind) continue;
            float range = o.Row.InteractionDistance;
            double dx = playerPos.X - o.Position.X, dy = playerPos.Y - o.Position.Y, dz = playerPos.Z - o.Position.Z;
            if (dx * dx + dy * dy + dz * dz > (double)range * range) continue;
            // smartpush.cpp:1211-1254: FUN_140dd3dd0 returns the first in-range category-6 node of matching type;
            // vfunc_6 gates on FUN_141402c90 (CanShowGatheringEffect), whereas vfunc_14 returns its recipe directly.
            return !checkEffect || host.CanShowGatheringEffect(recipeId) ? recipeId : 0;
        }
        return 0;
    }
    public bool IsCasting => castingActive;
    /// <summary>True whenever the own PC is in StateInteraction (0x19): active cast (0x8a), gather result (0x8b/0x8c),
    /// or Auto-Gathering Badge respawn wait (0x8d).</summary>
    public bool IsInInteraction => castingActive || OwnSub != 0;
    /// <summary>The local pc's held item (PC::GetHeldItem), shared with the npc interaction; null: none is tracked.</summary>
    public HeldItem Held { get; set; }
    public LiveInteractObject CastingTarget => castingTarget;
    public IReadOnlyDictionary<int, int> GatherCounts => gatherCounts;

    /// <summary>Raised after CInteractGatheringObject::vfunc_2 (interactobject.cpp:1475-1476) records a successful
    /// gathering completion (recipeId, count) into g_143ab3150.</summary>
    public Action<int, int> RecipeGathered;

    public LiveInteractObject ByName(string name) =>
        string.IsNullOrEmpty(name) ? null : byName.TryGetValue(name, out var o) ? o : null;

    /// <summary>
    /// WorldService field-load registration (worldservice_1.cpp:6871-6912): scans xblock entities carrying the
    /// MS2InteractObject model/mixin (tag 0x72f49865), creates each with initial state 0 and lowercase entity UUID name
    /// (FUN_141b70dd0 + ToLower, interactobject.cpp:365-366), then applies any InteractObject messages received while the
    /// field loaded.
    /// </summary>
    public void Attach(IReadOnlyList<FieldEntity> entities)
    {
        if (Attached) return;
        Attached = true;
        if (entities != null)
        {
            for (int i = 0; i < entities.Count; i++)
                if (entities[i].HasMixin(TelescopeModel)) telescopes.Add(entities[i]);
            foreach (var (e, row, name) in Registered(entities, table))
            {
                var (assetType, assetA, assetB) = MeshAssets(e);
                var obj = new LiveInteractObject
                {
                    Name = name,
                    RowId = row.Id,
                    Kind = (byte)row.Type,
                    State = 0,
                    Position = e.Position,
                    Rotation = e.Vector("Rotation"),
                    Scale = (float)e.Number("Scale", 1),
                    AssetType = IsMeshKind(row.Type) ? assetType : (byte)0,
                    AssetA = IsMeshKind(row.Type) ? assetA : "",
                    AssetB = IsMeshKind(row.Type) ? assetB : "",
                    Entity = e,
                    Row = row,
                };
                byName[name] = obj;
                list.Add(obj);
                Version++;
                host.OnObjectStateChanged(obj);   // CInteractObject::vfunc_1 ends with vfunc_3(nState), here 0 (interactobject.cpp:369)
            }
        }
        for (int i = 0; i < pending.Count; i++) Apply(pending[i]);
        pending.Clear();
    }

    /// <summary>The kinds the factory makes a CInteractMeshObject or a subclass of it for (worldservice_1.cpp:6884-6902):
    /// mesh, gathering, bill board and watch tower.</summary>
    public static bool IsMeshKind(int kind) =>
        kind == InteractObjectMessage.KindMesh || kind == InteractObjectMessage.KindGathering ||
        kind == InteractObjectMessage.KindBillBoard || kind == InteractObjectMessage.KindWatchTower;

    /// <summary>CInteractMeshObject::vfunc_1 (@0x1413febf0, interactobject.cpp:752-777): an MS2InteractMesh entity's assets are
    /// NifAsset (0x770e5fc6) and reactableAssetName (0xae1cf70e), an MS2InteractActor's are InitialSequence (0x3ff293c8) and
    /// reactableSequenceName (0x63c7b14a); any other model has none (type 0).</summary>
    public static (byte Type, string A, string B) MeshAssets(FieldEntity e)
    {
        if (e.HasMixin("MS2InteractMesh")) return (1, e.Get("NifAsset") ?? "", e.Get("reactableAssetName") ?? "");
        if (e.HasMixin("MS2InteractActor")) return (2, e.Get("InitialSequence") ?? "", e.Get("reactableSequenceName") ?? "");
        return (0, "", "");
    }

    /// <summary>
    /// The entities <see cref="Attach"/> registers, in its order, with their rows and names: an MS2InteractObject (model or
    /// mixin) with an id whose interactID row exists, named by its lowercase id; the first of a name wins and a later entity
    /// of that name is left out; a mesh-kind row on an entity of neither mesh model is left out before it takes the name
    /// (CInteractMeshObject::vfunc_1 returns 0 for it before CInteractObject::vfunc_1 sets the row and the name).
    /// </summary>
    public static List<(FieldEntity Entity, InteractObjectRow Row, string Name)> Registered(IReadOnlyList<FieldEntity> entities, InteractObjectTable table)
    {
        var found = new List<(FieldEntity, InteractObjectRow, string)>();
        if (entities == null || table == null) return found;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!IsInteractEntity(e)) continue;
            var row = table.Get((int)e.Number("interactID"));
            if (row == null) continue;
            string rawId = e.Raw?.Id;
            if (string.IsNullOrEmpty(rawId)) continue;
            string name = rawId.ToLowerInvariant();
            if (names.Contains(name)) continue;
            if (IsMeshKind(row.Type) && MeshAssets(e).Type == 0) continue;
            names.Add(name);
            found.Add((e, row, name));
        }
        return found;
    }

    /// <summary>
    /// The reactable models of a field's interact mesh objects where they differ from the entity's own: for each MS2InteractMesh
    /// object <see cref="Registered"/> gives with a mesh-kind row, the asset B that CInteractMeshObject::vfunc_1 (@0x1413febf0,
    /// interactobject.cpp:752-777) reads from reactableAssetName (0xae1cf70e) and FUN_1413ff690 (:909-921) sets as the entity's
    /// NifAsset, when it is a urn:llid other than NifAsset. That covers an entity hidden at the load (vfunc_3 sets IsVisible
    /// whatever the load had, <see cref="StateShownMeshes"/>) and a watch tower (its vfunc_3 @0x1414034e0 sets the asset while the
    /// player is near, <see cref="WatchTowerAsset"/>). An entity whose name an earlier one took has no object, so nothing ever
    /// sets its asset and it has none here.
    /// </summary>
    public static Dictionary<FieldEntity, string> ReactableModels(IReadOnlyList<FieldEntity> entities, InteractObjectTable table)
    {
        var models = new Dictionary<FieldEntity, string>();
        foreach (var (e, row, _) in Registered(entities, table))
        {
            if (!IsMeshKind(row.Type)) continue;
            var (type, a, b) = MeshAssets(e);
            if (type != 1 || !b.StartsWith("urn:llid:", StringComparison.Ordinal) || string.Equals(a, b, StringComparison.Ordinal)) continue;
            models[e] = b;
        }
        return models;
    }

    /// <summary>
    /// The MS2InteractMesh entities whose object's state sets IsVisible (0xa0b6b179): every one <see cref="Registered"/> gives
    /// with a mesh-kind row other than a watch tower. CInteractObject::vfunc_1 ends with vfunc_3(0) (interactobject.cpp:369),
    /// which sets IsVisible true (CInteractMeshObject::vfunc_3 @0x1413fef20, :781-819), so such an entity hidden at the load
    /// is drawn from its registration until a state 2 hides it. A watch tower's vfunc_3 (@0x1414034e0, :1721-1734) never sets
    /// IsVisible, so its entity keeps the load's.
    /// </summary>
    public static HashSet<FieldEntity> StateShownMeshes(IReadOnlyList<FieldEntity> entities, InteractObjectTable table)
    {
        var shown = new HashSet<FieldEntity>();
        foreach (var (e, row, _) in Registered(entities, table))
            if (IsMeshKind(row.Type) && row.Type != InteractObjectMessage.KindWatchTower && MeshAssets(e).Type == 1) shown.Add(e);
        return shown;
    }

    /// <summary>FUN_1413ff690 (@0x1413ff690, interactobject.cpp:909-921) for an MS2InteractMesh object: SetAssetIdProperty
    /// NifAsset (0x770e5fc6) to <paramref name="asset"/>, the asset <see cref="MeshDraw"/> gives. Sets and returns
    /// <see cref="LiveInteractObject.ShowsAssetB"/>; a null asset (state 2: vfunc_3 returns before FUN_1413ff690) leaves the
    /// entity's asset as it was. Any other asset type is left alone.</summary>
    public static bool ApplyMeshAsset(LiveInteractObject o, string asset)
    {
        if (o == null) return false;
        if (o.AssetType == 1 && asset != null)
            o.ShowsAssetB = !string.Equals(asset, o.AssetA, StringComparison.Ordinal) && string.Equals(asset, o.AssetB, StringComparison.Ordinal);
        return o.ShowsAssetB;
    }

    /// <summary>What CInteractMeshObject::vfunc_3 (@0x1413fef20, interactobject.cpp:781-819) does to a mesh object's entity
    /// for its state. State 2 sets IsVisible (0xa0b6b179) false and returns: <paramref name="asset"/> is null and
    /// <paramref name="collision"/> -1, the asset and the box stay as they were. Any other state sets IsVisible, applies asset A
    /// (state 0) or B (FUN_1413ff690: an MS2InteractMesh's NifAsset, an MS2InteractActor's sequence played once, PlayAnimation
    /// 1.0f, false) and SetCollision of the row's NormalCollision (state 0) or ReactableCollision: non-zero makes the box
    /// (MakeNxBoxController), zero releases it (ReleaseActor).
    /// False for an object that is not a mesh object, and for a watch tower, whose own vfunc_3 (@0x1414034e0, :1721-1734)
    /// sets neither IsVisible nor the box and applies the asset only while the player is near (<see cref="WatchTowerAsset"/>).</summary>
    public static bool MeshDraw(LiveInteractObject o, out bool visible, out string asset, out int collision)
    {
        visible = true; asset = null; collision = -1;
        if (o?.Row == null || o.AssetType == 0 || !IsMeshKind(o.Kind) || o.Kind == InteractObjectMessage.KindWatchTower) return false;
        if (o.State == 2) { visible = false; return true; }
        bool first = o.State == 0;
        asset = first ? o.AssetA : o.AssetB;
        collision = first ? o.Row.NormalCollision : o.Row.ReactableCollision;
        return true;
    }

    /// <summary>CInteractObject::UpdateStateEffect (@0x1413fe500, interactobject.cpp:627-634) for the object's state: the
    /// effect to show (vfunc_13, @0x1413fe7d0: state 0 the row's normal effect, 1 its reactable effect, else none), or null to
    /// clear it, when the row's use mask (FUN_1413fdfc0) or the state's mask (GetStateQuestMask) fails. ShowStateEffect
    /// (@0x1413fda50, :451-471) keeps an effect up while the shown state is the same and sets the shown state only when it
    /// plays one, at the object's position + 1 z with its rotation; ClearStateEffect resets it to 3. The host plays and
    /// removes it (<see cref="IInteractHost.OnObjectStateChanged"/>); this sets <see cref="LiveInteractObject.ShownState"/>.
    /// Returns whether the shown effect changes, and the effect to show (empty: none). A gathering object's vfunc_13
    /// (@0x1414028c0, :1504-1509) gives its effect only when <see cref="IInteractHost.CanShowGatheringEffect"/>.</summary>
    /// <summary>DAT_143aacd50, the empty mask GetStateQuestMask gives a state other than 0 and 1 (it passes).</summary>
    static readonly QuestMaskTable.Mask EmptyMask = new();

    public bool StateEffect(LiveInteractObject o, out string effect)
    {
        effect = "";
        if (o?.Row == null) return false;
        if (o.Kind == InteractObjectMessage.KindWatchTower) return WatchTowerEffect(o, out effect);
        return UpdateStateEffect(o, out effect);
    }

    /// <summary>The non-virtual CInteractObject::UpdateStateEffect (@0x1413fe500, interactobject.cpp:627-634): the use mask and
    /// the state's mask, then ShowStateEffect or ClearStateEffect, for every kind (WorldService::FUN_141bc5e20 calls it on a
    /// watch tower too).</summary>
    bool UpdateStateEffect(LiveInteractObject o, out string effect)
    {
        effect = "";
        string want = null;
        if (CheckQuestMask(o) && QuestMaskTable.Check(o.State == 0 ? o.Row.MaskNormal : o.State == 1 ? o.Row.MaskReactable : EmptyMask, questLookup))
        {
            if (o.ShownState == o.State) return false;
            want = o.Kind == InteractObjectMessage.KindGathering && !host.CanShowGatheringEffect(o.Row.GatheringRecipeId) ? "" : o.State == 0 ? o.Row.EffectNormal : o.State == 1 ? o.Row.EffectReactable : "";
        }
        bool wasUp = o.ShownState != 3;
        o.ShownState = 3;
        if (!string.IsNullOrEmpty(want)) { o.ShownState = o.State; effect = want; return true; }
        return wasUp;
    }

    /// <summary>
    /// A watch tower's state effect, with no mask check. Near: ShowStateEffect (vfunc_3 @0x1414034e0, interactobject.cpp:1721-1734,
    /// and vfunc_11's near branch, :1760-1767): the effect of the state (vfunc_13, @0x1413fe7d0) unless the shown state is the
    /// same. Far: vfunc_11's far branch ClearStateEffect (:1769-1772); a state change while far (vfunc_3 with m_bNear 0) does
    /// nothing, and the effect is already cleared then.
    /// </summary>
    static bool WatchTowerEffect(LiveInteractObject o, out string effect)
    {
        effect = "";
        if (!o.Near)
        {
            if (o.ShownState == 3) return false;
            o.ShownState = 3;
            return true;
        }
        if (o.ShownState == o.State) return false;
        bool wasUp = o.ShownState != 3;
        o.ShownState = 3;
        string want = o.State == 0 ? o.Row.EffectNormal : o.State == 1 ? o.Row.EffectReactable : "";
        if (!string.IsNullOrEmpty(want)) { o.ShownState = o.State; effect = want; return true; }
        return wasUp;
    }

    /// <summary>
    /// WorldService::FUN_141bc5e20 (@0x141bc5e20, worldservice_1.cpp:4530-4540): every object's state effect again
    /// (<see cref="UpdateStateEffect"/>), skipping those whose kind (vfunc_5) is not <paramref name="category"/> unless it is 0.
    /// The world update runs it with 0 when the quest manager marks the quests changed (m_978, FUN_141bd3860:
    /// questmanager_2.cpp:1182, 1417), after the portals' masks and before the lifts and the npcs (worldservice_1.cpp:9833-9839).
    /// Each object whose shown effect changes goes to <see cref="IInteractHost.OnStateEffectChanged"/>.
    /// </summary>
    public void RefreshStateEffects(int category = 0)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o.Row == null || category != 0 && o.Kind != category) continue;
            if (UpdateStateEffect(o, out string effect)) host.OnStateEffectChanged(o, effect);
        }
    }

    /// <summary>The asset a watch tower applies (FUN_1413ff690: asset A in state 0, else B) while the player is near
    /// (vfunc_3 @0x1414034e0, :1729-1733; vfunc_11's near branch, :1764-1766), else null. Its entity's IsVisible and box are
    /// never set by its state.</summary>
    public static string WatchTowerAsset(LiveInteractObject o) =>
        o != null && o.Kind == InteractObjectMessage.KindWatchTower && o.Near && o.Row != null && o.AssetType != 0
            ? (o.State == 0 ? o.AssetA : o.AssetB) : null;

    /// <summary>The 2D distance a watch tower counts as near under (vfunc_11, interactobject.cpp:1753-1754).</summary>
    public const float WatchTowerNearDistance = 2000f;

    /// <summary>
    /// CInteractWatchTowerObject::vfunc_11 (@0x1414035d0, interactobject.cpp:1746-1773), run for every object each frame by
    /// WorldService::FUN_141bcb830 (worldservice_1.cpp:9666-9670): near is the local player within 2000 of the object's
    /// position, x and y only (GetDistance2D @0x141403f20, float); with no local player it is far. Only a change does
    /// anything: the host redraws the effect and the asset (<see cref="WatchTowerEffect"/>, <see cref="WatchTowerAsset"/>).
    /// EnableHighlight / DisableDynamicUpdate have no draw effect here.
    /// </summary>
    void TickWatchTower(LiveInteractObject o, Vec3 playerPos)
    {
        bool near = false;
        if (host.HasPlayer)
        {
            float dx = (float)playerPos.X - (float)o.Position.X, dy = (float)playerPos.Y - (float)o.Position.Y;
            near = MathF.Sqrt(dx * dx + dy * dy) < WatchTowerNearDistance;
        }
        if (o.Near == near) return;
        o.Near = near;
        host.OnObjectStateChanged(o);
    }

    public static bool IsInteractEntity(FieldEntity e) =>
        string.Equals(e.ModelName, "MS2InteractObject", StringComparison.OrdinalIgnoreCase) || e.HasMixin("MS2InteractObject");

    // ---- Recv: CSceneStateGame::OnInteractObject (@0x14172d0f0, scenestategame.cpp:6218-6494) ------------------------

    public void Apply(InteractObjectMessage m)
    {
        if (!Attached) { pending.Add(m); return; }
        switch (m.Mode)
        {
            case InteractObjectMessage.ModeState:
                ApplyState(m.Name, m.State, m.Kind, null);
                break;
            case InteractObjectMessage.ModeStates:
                if (m.Entries != null)
                    for (int i = 0; i < m.Entries.Count; i++)
                    {
                        var e = m.Entries[i];
                        ApplyState(e.Name, e.State, e.Kind, e.Kind == InteractObjectMessage.KindGathering ? e.RespawnTick : null);
                    }
                break;
            case InteractObjectMessage.ModeKindState:
                // WorldService::FUN_141bc6930 (@0x141bc6930, worldservice_1.cpp:4667-4678)
                for (int i = 0; i < list.Count; i++)
                {
                    var o = list[i];
                    if (o.RowId != m.RowId) continue;
                    SetState(o, m.State);
                }
                break;
            case InteractObjectMessage.ModeAllState:
                // WorldService::FUN_141bc6a20 (@0x141bc6a20, worldservice_1.cpp:1226-1235)
                for (int i = 0; i < list.Count; i++) SetState(list[i], m.State);
                break;
            case InteractObjectMessage.ModeMessage:
                ApplyMessage(m);
                break;
            case InteractObjectMessage.ModeAdd:
                ApplyAdd(m);
                break;
            case InteractObjectMessage.ModeRemove:
                ApplyRemove(m);
                break;
            case InteractObjectMessage.ModeResult:
                ApplyResult(m);
                break;
            case InteractObjectMessage.ModeNotice:
                ApplyNotice(m);
                break;
            case InteractObjectMessage.ModeWeapon:
                // SSG_INTERACT_WEAPON (scenestategame.cpp:6482-6490): FindPCById(pcId), then PC::FUN_14165f1f0(weaponId, 1)
                // for any pc the field shows; an unknown pc takes nothing
                if (m.PcId == host.LocalObjectId) Held?.Hold(m.WeaponId, host.ItemExists(m.WeaponId));
                else host.HoldOtherPcWeapon(m.PcId, m.WeaponId);
                break;
        }
    }

    /// <summary>WorldService::FUN_141bc6860 / FUN_141bc6760 (worldservice_1.cpp:4640-4664).</summary>
    void ApplyState(string name, byte state, byte kind, int? respawnTick)
    {
        var obj = ByName(name);
        if (obj == null || !KindMatches(obj, kind)) return;
        SetState(obj, state);
        if (respawnTick.HasValue && obj.Kind == InteractObjectMessage.KindGathering)
            obj.RespawnTickMs = respawnTick.Value;
    }

    void SetState(LiveInteractObject obj, byte state)
    {
        obj.State = state;
        host.OnObjectStateChanged(obj);
    }

    /// <summary>SSG_INTERACT_MSG (mode 5, scenestategame.cpp:6223-6235 -> CInteractObject::vfunc_2).</summary>
    void ApplyMessage(InteractObjectMessage m)
    {
        var obj = ByName(m.Name);
        if (obj == null || !KindMatches(obj, m.Kind)) return;
        switch (obj.Kind)
        {
            case InteractObjectMessage.KindGathering:
            {
                // CInteractGatheringObject::vfunc_2 (@0x141402490, interactobject.cpp:1450-1478)
                SetState(obj, 0);
                if (obj.Row != null) obj.RespawnTickMs = host.NowMs + obj.Row.ResetTimeMs;
                int recipeId = obj.Row?.GatheringRecipeId ?? 0;
                if (recipeId != 0 && m.GatherType == 0)
                {
                    gatherCounts.TryGetValue(recipeId, out int have);
                    gatherCounts[recipeId] = have + m.GatherCount;
                    RecipeGathered?.Invoke(recipeId, m.GatherCount);
                }
                if (host.HasPlayer && obj.Row != null)
                {
                    // StateInteraction::vfunc_4 sub 0x8b (successAni) when gatherType == 0, else 0x8c (failAni)
                    // (stateinteractdata.cpp:299-318)
                    string anim = m.GatherType == 0 ? obj.Row.SuccessAni : obj.Row.FailAni;
                    // CInteractGatheringObject::vfunc_2 (interactobject.cpp:1460-1469): StateInteractData carries
                    // m_nObjectId, m_strObjectId = GetName(), m_nFlag = 1, and empty m_strAnim
                    SetOwnState(m.GatherType == 0 ? SubInteractSuccess : SubInteractFail, obj.RowId, "", obj.Name, autoFlag: true);
                    if (string.IsNullOrEmpty(anim))
                        EndOwnResult();
                    else
                        host.PlayPlayerAnim(anim, loop: false);
                }
                break;
            }
            case InteractObjectMessage.KindUi:
                // CInteractUIObject::vfunc_2 (@0x141400260, interactobject.cpp:1045-1056)
                if (obj.Row != null && !string.IsNullOrEmpty(obj.Row.UiSwf))
                {
                    int id = host.OnOpenUiDialog(obj.Row.UiSwf, obj.Row.UiValue ?? "");
                    if (id != 0) obj.DialogId = id;
                }
                break;
            case InteractObjectMessage.KindTelescope:
                UseTelescope(obj);
                break;
        }
    }

    /// <summary>The telescope entities' model (WorldService m_208 tag 0x62f7a42c, mypc.cpp:3030).</summary>
    public const string TelescopeModel = "MS2Telescope";
    /// <summary>TelescopeFindDistance's Define default (unit_1402ab440_constantsblocks.cpp:839).</summary>
    public const float DefaultTelescopeFindDistance = 300f;
    /// <summary>s_strUseTelescope (0x143ad97b8, interactobject.cpp:46).</summary>
    public const string UseTelescopeSound = "PC_use_telescope";
    /// <summary>The cut scene cinematic id the telescope starts (interactobject.cpp:983) and its skip state (:984).</summary>
    public const int TelescopeCinematicId = 9, TelescopeSkipState = 3;

    /// <summary>
    /// MyPC::FindTelescopeEntity (@0x141529750, mypc.cpp:3028-3042): the nearest MS2Telescope entity strictly within
    /// <paramref name="distance"/> by 3D distance (WorldService::FUN_141bcfd30(0x62f7a42c, at, distance, 1, 0),
    /// worldservice_1.cpp:5837-5868), or null; null too when that entity's CameraIDs give no id (XmlSplit over ","). A nearer
    /// telescope without cameras hides a farther one with them.
    /// </summary>
    public FieldEntity FindTelescopeEntity(Vec3 at, float distance)
    {
        FieldEntity best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < telescopes.Count; i++)
        {
            var e = telescopes[i];
            var p = e.Position;
            float dx = (float)at.X - (float)p.X, dy = (float)at.Y - (float)p.Y, dz = (float)at.Z - (float)p.Z;
            float d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (d < distance && d < bestDist) { bestDist = d; best = e; }
        }
        if (best == null || TelescopeCameraIds(best).Count == 0) return null;
        return best;
    }

    /// <summary>The field's MS2Telescope entities (m_208's tag list).</summary>
    public IReadOnlyList<FieldEntity> Telescopes => telescopes;

    /// <summary>The CameraIDs property (0x5aec4213) split over "," into ints (XmlSplit, mypc.cpp:3036-3038).</summary>
    public static List<int> TelescopeCameraIds(FieldEntity e) => Guide.GuideXml.Ints(e.Get("CameraIDs") ?? "");

    /// <summary>An efd::Color property (FUN_140b27ec0) as the telescope packs it: 0xFF000000 | r, g, b each (int)(c * 255f) &amp; 0xff
    /// (interactobject.cpp:997-998, :1002-1003). A missing property is black.</summary>
    public static uint TelescopeColor(FieldEntity e, string key)
    {
        var c = e.Numbers(key);
        float r = c is { Length: > 0 } ? (float)c[0] : 0f, g = c is { Length: > 1 } ? (float)c[1] : 0f, b = c is { Length: > 2 } ? (float)c[2] : 0f;
        return ((uint)(int)(r * 255.0f) & 0xffu) << 16 | 0xff000000u | ((uint)(int)(g * 255.0f) & 0xffu) << 8 | ((uint)(int)(b * 255.0f) & 0xffu);
    }

    /// <summary>
    /// CInteractTelescopeObject::vfunc_2 (@0x1413ff980, interactobject.cpp:964-1009), the server's interact message for a
    /// telescope. Without the local player nothing happens. MyPC::FUN_141529900 (mypc.cpp:3046-3060) finds the telescope
    /// (<see cref="FindTelescopeEntity"/>) and queues its CameraIDs as trigger camera steps; when it finds one the object is
    /// active, the use sound plays, the sub scene becomes the cinematic one (0x6200041), and the cut scene cinematic pane, when
    /// there is one, starts cinematic 9 with an empty text and shows the skip prompt in state 3: the key cap is
    /// s_cutscene_telescope_keycap (common 0x666), or with a gamepad the action key 0x49409's name, and the label
    /// s_cutscene_telescope_keydesc (common 0x667); the object then hears the pane's skip (NotifyCutSceneCinematicSkip). Last the
    /// telescope's own fog replaces the field's: EnableFog, FogNear, FogFar and FogColor for the depth fog, EnableHeightFog,
    /// HeightFogColor, HeightFogUpperZ, HeightFogLowerZ and HeightFogPercentage for the height fog (the property hashes
    /// 0x4c87bc48, 0x65832be6, 0xf8696656, 0x22a89b35 and 0x554eb57d, 0x85eb5e6b, 0x2c1b71fe, 0xc55896f7, 0xc9603b18 take the
    /// names in the order OnCutSceneSkip puts back the field's fog of the same kinds).
    /// STILL-OPEN: a use while the view is on registers the skip again in the client; whether NotifySystem then holds the
    /// delegate twice is not checked, and here it is held once. The client writes the found entity into the object's own m_ent, so a use that finds none leaves the object
    /// without an entity (its state effect stops, vfunc_3 :382); here the object keeps its entity and the find is in
    /// <see cref="LiveInteractObject.TelescopeEntity"/>. The property name of each hash is not checked against the hash.
    /// </summary>
    void UseTelescope(LiveInteractObject obj)
    {
        if (!host.HasPlayer) return;
        var ent = FindTelescopeEntity(host.PlayerPosition, host.TelescopeFindDistance);
        obj.TelescopeEntity = ent;
        if (ent == null) return;
        host.QueueCameraSteps(TelescopeCameraIds(ent));
        obj.TelescopeActive = true;
        host.PlaySystemSound(UseTelescopeSound);
        host.SetSubScene(CutSceneCinematic.CinematicSubScene);
        if (host.Cinematic is { } help)
        {
            string title = host.Common(0x666);
            if (host.GamepadActive) title = host.ActionKeyName(0x49409, 2);
            help.StartCinematic(TelescopeCinematicId, "");
            help.SetSkip(TelescopeSkipState, title, host.Common(0x667));
            if (obj.TelescopeSkip == null)
            {
                var o = obj;
                obj.TelescopeSkip = () => OnTelescopeSkip(o);
                help.Skipped += obj.TelescopeSkip;
            }
        }
        host.SetFogRange(ent.Bool("EnableFog"), (float)ent.Number("FogNear"), (float)ent.Number("FogFar"), TelescopeColor(ent, "FogColor"));
        host.SetFogEffect(ent.Bool("EnableHeightFog"), TelescopeColor(ent, "HeightFogColor"), (float)ent.Number("HeightFogUpperZ"),
                          (float)ent.Number("HeightFogLowerZ"), (float)ent.Number("HeightFogPercentage"));
    }

    /// <summary>
    /// CInteractTelescopeObject::OnCutSceneSkip (@0x1413fff60, interactobject.cpp:1012-1028): the trigger camera back at once
    /// (CTriggerService::FUN_141863460(0)), the field's sub scene (0x620001d), the field's mapxblock fog back when there is field
    /// data, the skip no longer heard, and the object no longer active. The object's release (the dtor, :956-960) runs it
    /// while active (<see cref="Release"/>).
    /// </summary>
    public void OnTelescopeSkip(LiveInteractObject obj)
    {
        host.ResetTriggerCamera();
        host.SetSubScene(0x620001d);
        if (host.FieldFog is { } f)
        {
            host.SetFogRange(f.Fog, f.FogNear, f.FogFar, f.FogColor);
            host.SetFogEffect(f.HeightFog, f.HeightFogColor, f.HeightFogUpper, f.HeightFogLower, f.HeightFogPercentage);
        }
        if (obj.TelescopeSkip != null)
        {
            if (host.Cinematic is { } help) help.Skipped -= obj.TelescopeSkip;
            obj.TelescopeSkip = null;
        }
        obj.TelescopeActive = false;
    }

    /// <summary>The field's objects go (the field's unload, a new field's objects replace these): each object's dtor; an
    /// active telescope's (~CInteractTelescopeObject, interactobject.cpp:956-960) skips its view first.</summary>
    public void Release()
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].TelescopeActive) OnTelescopeSkip(list[i]);
    }

    /// <summary>SSG_INTERACT_ADD (mode 9, scenestategame.cpp:6310-6406): mesh (1) and billboard (8) rows spawn dynamically,
    /// and, as a deliberate deviation from the stock client, gathering (6) rows too (<see cref="IsGatheringAdd"/>).
    /// The client never looks up an existing entity here: every add factories a new entity at the sent transform
    /// (FactoryEntity, :6332/:6351), so a field entity of the same name or position is never reused.</summary>
    void ApplyAdd(InteractObjectMessage m)
    {
        var row = table?.Get(m.RowId);
        if (row == null) return;
        bool gathering = IsGatheringAdd(row, m);
        if (!gathering && row.Type != InteractObjectMessage.KindMesh && row.Type != InteractObjectMessage.KindBillBoard) return;
        // only these two entity models are made (:6332, :6351); any other leaves no object
        if (m.Model != "MS2InteractMesh" && m.Model != "MS2InteractActor") return;
        if (!gathering && m.Kind != InteractObjectMessage.KindMesh && m.Kind != InteractObjectMessage.KindBillBoard) return;
        if (string.IsNullOrEmpty(m.Name)) return;
        // the name stays as sent (SetName(strName), :6394): the starts and ends name it back to the server that way;
        // byName finds it under either case
        string key = m.Name;
        // a name already live is dropped with the remove's teardown before the new entity takes it (the client's
        // factory makes a second entity; ours are keyed by name, so the first one goes as a remove does)
        if (byName.TryGetValue(key, out var existing)) Drop(existing);
        // the entity's assets (:6332-6367): an MS2InteractMesh gets NifAsset and reactableAssetName only when both urns are
        // sent, each as "urn:gamebryo-scenegraph:" + the name; an MS2InteractActor gets its KfmAsset and the two sequence
        // names only when an animation file is sent. Otherwise the factory's empty values stay.
        byte assetType = m.Model == "MS2InteractMesh" ? (byte)1 : (byte)2;
        string assetA = "", assetB = "";
        if (assetType == 1 && !string.IsNullOrEmpty(m.AssetA) && !string.IsNullOrEmpty(m.AssetB))
        {
            assetA = "urn:gamebryo-scenegraph:" + m.AssetA;
            assetB = "urn:gamebryo-scenegraph:" + m.AssetB;
        }
        else if (assetType == 2 && !string.IsNullOrEmpty(m.Anim))
        {
            assetA = m.AssetA ?? "";
            assetB = m.AssetB ?? "";
        }
        var obj = new LiveInteractObject
        {
            Name = key,
            RowId = m.RowId,
            // a gathering add is a gathering object whatever nKind it was sent with, as a field gathering object is
            // (Attach: the row's type), so its later state, message and remove packets match it as kind 6
            Kind = gathering ? InteractObjectMessage.KindGathering : m.Kind,
            WireKind = m.Kind,
            State = m.State,
            Position = new Vec3(m.Position.X, m.Position.Y, m.Position.Z),
            Rotation = new Vec3(m.Rotation.X, m.Rotation.Y, m.Rotation.Z),
            Scale = m.Scale,
            Model = m.Model,
            Anim = m.Anim,
            AssetType = assetType,
            AssetA = assetA,
            AssetB = assetB,
            BoardOwner = m.BoardOwner,
            BoardText = m.BoardText,
            Spawned = true,
            Row = row,
        };
        byName[key] = obj;
        list.Add(obj);
        Version++;
        host.OnObjectStateChanged(obj);
    }

    /// <summary>
    /// Deliberate deviation from the stock client, for parity with a server that spawns its gathering nodes: the client's
    /// add takes only rows of type 1 or 8 (scenestategame.cpp:6330) and builds a CInteractGatheringObject only from a field
    /// entity's interactID at load (worldservice_1.cpp:6895). A server whose field data names no gathering entities (their
    /// interactIDs are 0, which the load skips: CInteractObjectData::Get gives no row) instead adds each node, row type 6,
    /// sent with nKind 6 or 1. Such an add becomes a gathering object exactly like a field one (mastery mark, minimap icon,
    /// the gathering message's hide and respawn, the daily-limit effect hide, the server's remove). Its later state, states,
    /// message and result packets match it by kind 6 or by the nKind the add sent (<see cref="KindMatches"/>).
    /// </summary>
    static bool IsGatheringAdd(InteractObjectRow row, InteractObjectMessage m) =>
        row.Type == InteractObjectMessage.KindGathering
        && (m.Kind == InteractObjectMessage.KindGathering || m.Kind == InteractObjectMessage.KindMesh);

    /// <summary>The client's `vfunc_5() != nKind` test of the state, message and result packets (scenestategame.cpp:6230/6246,
    /// worldservice_1.cpp:4640-4664): the object's kind, or, for a server's gathering add, the nKind that add sent
    /// (<see cref="LiveInteractObject.WireKind"/>, the deviation of <see cref="IsGatheringAdd"/>).</summary>
    static bool KindMatches(LiveInteractObject obj, byte kind) =>
        obj.Kind == kind || (kind != 0 && obj.WireKind == kind);

    /// <summary>SSG_INTERACT_REMOVE (mode 10, scenestategame.cpp:6408-6432 -> WorldService::FUN_141bc5d60).</summary>
    void ApplyRemove(InteractObjectMessage m)
    {
        var obj = ByName(m.Name);
        if (obj == null) return;
        if (!string.IsNullOrEmpty(m.Effect)) host.OnObjectRemoveEffect(obj, m.Effect);
        Drop(obj);
    }

    /// <summary>WorldService::FUN_141bc5d60's teardown of one object (the remove, and a live name a new add takes): the
    /// pick and cast on it end, an active telescope skips its view, and the object leaves the lists and the host.</summary>
    void Drop(LiveInteractObject obj)
    {
        if (polled == obj) polled = null;
        if (castingTarget == obj) CancelCast();
        if (obj.TelescopeActive) OnTelescopeSkip(obj);   // ~CInteractTelescopeObject (interactobject.cpp:956-960)
        byName.Remove(obj.Name);
        list.Remove(obj);
        Version++;
        host.OnObjectRemoved(obj);
    }

    /// <summary>SSG_INTERACT_RESULT (mode 13, scenestategame.cpp:6236-6309).</summary>
    void ApplyResult(InteractObjectMessage m)
    {
        switch (m.Result)
        {
            case 0:
            {
                var obj = ByName(m.Name);
                if (obj == null || !KindMatches(obj, m.Kind)) return;
                // CInteractObject::vfunc_12 (@0x1413fe5d0, interactobject.cpp:647-665): success effect
                if (obj.Row != null && !string.IsNullOrEmpty(obj.Row.EffectSuccess))
                    host.OnObjectSuccessEffect(obj, obj.Row.EffectSuccess);
                if (obj.Row != null && obj.Row.Collection != 0 && collectedIds.Add(obj.RowId))
                {
                    if (obj.Kind == InteractObjectMessage.KindTelescope)
                    {
                        TelescopeFound?.Invoke(obj.RowId);
                        host.SystemNotice(host.Common(0x897), 3);
                        host.PlaySystemSound(TelescopeFoundSound);
                    }
                }
                break;
            }
            case 1:
                host.SystemNotice(ClientFormat.Format(host.Common(0x895), (int)m.Result));
                break;
            case 12:
            case 6:
                break;
            case 4:
            {
                var obj = ByName(m.Name);
                if (obj?.Row == null) return;
                host.SystemNotice(ClientFormat.Format(host.Common(0x7c9), host.ItemName(obj.Row.ItemCode)));
                break;
            }
            case 13:
            {
                var obj = ByName(m.Name);
                if (obj?.Row == null) return;
                string mType = host.MasteryTypeName(obj.Row.MasteryType);
                string mGrade = host.MasteryGradeName(obj.Row.MasteryType, obj.Row.MasteryValue);
                host.SystemNotice(ClientFormat.Format(host.Common(0x896), mType, mGrade));
                break;
            }
            case 7: host.SystemNotice(host.Common(0x891)); break;
            case 2: host.SystemNotice(host.Common(0x892)); break;
            case 3: host.SystemNotice(host.Common(0x893)); break;
            case 5: host.SystemNotice(host.Common(0x894)); break;
        }
    }

    /// <summary>SSG_INTERACT_NOTICE (mode 14, scenestategame.cpp:6469-6481).</summary>
    void ApplyNotice(InteractObjectMessage m)
    {
        string fmt = host.InteractNoticeText(m.NameId);
        string msg = ClientFormat.Format(fmt, m.NoticeArg);
        if (m.Channel == host.Channel && m.MapId == host.FieldId) host.SystemNotice(msg, 10);
        else host.ChatNotice(msg);
    }

    // ---- Queries & Gates ---------------------------------------------------------------------------------------------

    /// <summary>FUN_141275260(0x2f7, 1, 1): the notice for a shut-down interact object (interactobject.cpp:403).</summary>
    public const int ShutdownNotice = 0x2f7;

    /// <summary>MyPC::FUN_141527160(0x19) (mypc.cpp:1873): StateInteraction may be entered only from idle (1), the emotion
    /// states (0xb, 0xf), riding (0x21) and 0x3a.</summary>
    public static bool StateAllowsInteraction(int stateId) => stateId is 1 or 0xb or 0xf or 0x21 or 0x3a;

    /// <summary>CInteractObject::vfunc_7 (@0x141404070; WatchTower @0x1414034c0 = 0; Gathering @0x141402940).</summary>
    public bool IsReactable(LiveInteractObject obj)
    {
        if (obj == null || obj.Row == null) return false;
        if (obj.Kind == InteractObjectMessage.KindWatchTower) return false;
        if (obj.State != 1) return false;
        if (obj.Kind == InteractObjectMessage.KindGathering)
        {
            if (obj.RespawnTickMs != 0) return false;
            if (!host.HasPlayer) return false;
            if (obj.Row.GatheringRecipeId != 0 && !host.CanGatherRecipe(obj.Row.GatheringRecipeId)) return false;
        }
        return true;
    }

    /// <summary>CInteractObject::CheckHomePrivilege (@0x1413fe040, interactobject.cpp:544-555): no player or row refuses; a row with
    /// no homePrivilege check passes; otherwise the own house's privilege list holds the row id.</summary>
    bool CheckHomePrivilege(LiveInteractObject obj) =>
        host.HasPlayer && obj.Row != null && (obj.Row.HomePrivilegeCheck == 0 || host.HasHomeInteractPrivilege(obj.RowId));

    /// <summary>CInteractObject::CheckArenaTeam (@0x1413fe120, interactobject.cpp:557-573): no player or row refuses; a row with no
    /// canInteractTeamId passes; otherwise the local player's PvP point must be that id.</summary>
    bool CheckArenaTeam(LiveInteractObject obj) =>
        host.HasPlayer && obj.Row != null && (obj.Row.CanInteractTeamId == 0 || host.OwnPvpPoint == obj.Row.CanInteractTeamId);

    /// <summary>CInteractObject::FUN_1413fdfc0 (@0x1413fdfc0): quest mask check on m_maskUse.</summary>
    bool CheckQuestMask(LiveInteractObject obj) => obj.Row != null && QuestMaskTable.Check(obj.Row.MaskUse, questLookup);

    bool CheckItemRequirement(LiveInteractObject obj) =>
        obj.Row != null && (obj.Row.ItemCode == 0 || host.HasRequiredItem(obj.Row.ItemCode, obj.Row.ItemRank, obj.Row.ItemConsume));

    bool HasAnyRequiredEffect(LiveInteractObject obj)
    {
        if (obj.Row == null) return false;
        var req = obj.Row.ConditionEffects;
        if (req.Length == 0) return true;
        for (int i = 0; i < req.Length; i++)
            if (host.HasAdditionalEffect(req[i].Id, req[i].Level)) return true;
        return false;
    }

    bool HasRequiredMastery(LiveInteractObject obj) =>
        obj.Row != null && (obj.Row.MasteryType == 0 || host.MasteryGrade(obj.Row.MasteryType) >= obj.Row.MasteryValue);

    /// <summary>UIItemBillBoardDialog::GetBillboardOwner (interactobject.cpp:1677): owner id of the currently open
    /// billboard card dialog, or 0 when closed. Checked by CInteractBillBoardObject::vfunc_4 (@0x141403390).</summary>
    public Func<long> OpenBillboardOwner;

    /// <summary>CInteractObject::vfunc_4 (@0x1413fd740, interactobject.cpp:391-419; CInteractBillBoardObject::vfunc_4
    /// @0x141403390, interactobject.cpp:1670): all gates to send interact packets. A shut-down object (the game event list,
    /// :401) shows common string 0x2f7 and is refused.</summary>
    public bool CanUse(LiveInteractObject obj)
    {
        if (obj == null || obj.Row == null || obj.State != 1 || !host.HasPlayer) return false;
        if (obj.Kind == InteractObjectMessage.KindWatchTower) return false;
        if (obj.Kind == InteractObjectMessage.KindBillBoard && OpenBillboardOwner?.Invoke() is long cur && cur != 0 && cur == obj.BoardOwner)
            return false;
        if (host.IsInteractObjectShutdown(host.FieldId, obj.Row.Id))
        {
            host.SystemNotice(host.Common(ShutdownNotice));
            return false;
        }
        return CheckHomePrivilege(obj) && CheckArenaTeam(obj) && HasAnyRequiredEffect(obj)
            && CheckQuestMask(obj) && CheckItemRequirement(obj) && HasRequiredMastery(obj);
    }

    /// <summary>WorldService::FUN_141bc6090 (@0x141bc6090, worldservice_1.cpp:4546-4578): nearest interact object within
    /// its own row's interactionDistance (3D Euclidean, MS2 axes). Zero allocations.</summary>
    public LiveInteractObject FindNearest(Vec3 pos, bool skipDisabled)
    {
        float best = float.MaxValue;
        LiveInteractObject found = null;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o.Row == null) continue;
            if (skipDisabled && !IsReactable(o)) continue;
            float range = o.Row.InteractionDistance;
            float dist = Distance(pos, o.Position);
            if (dist > range || dist > best) continue;
            best = dist;
            found = o;
        }
        return found;
    }

    /// <summary>GuideWorld::InteractObject(interactId) (WorldService::FUN_141bc6510 @0x141bc6510, worldservice_1.cpp:4608):
    /// nearest interact object of a row id regardless of range.</summary>
    public (float Distance, int State)? NearestOfRow(Vec3 pos, int rowId)
    {
        float best = float.MaxValue;
        LiveInteractObject found = null;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o.RowId != rowId) continue;
            float dist = Distance(pos, o.Position);
            if (dist > best) continue;
            best = dist;
            found = o;
        }
        return found == null ? null : (best, found.State);
    }

    /// <summary>GuideWorld::NearestInteractableUsable (InteractableCondition): nearest reactable object's vfunc_4().</summary>
    public bool? NearestUsable(Vec3 pos) => FindNearest(pos, skipDisabled: true) is { } o ? CanUse(o) : null;

    /// <summary>
    /// The action-key poll's interact part before the portal (Unk_ActionKeyManager::Update @0x140952ef0,
    /// actionkeyobject.cpp:549: the actions sit in a CRBMap, so they are polled by ascending key and the first that takes
    /// the key wins): GatheringAction (key 4, <see cref="PollGathering"/>), then InteractAction (key 0x12, kinds other than
    /// 6 and 8). The portal (0x13) and the billboard action (0x18, <see cref="PollBillBoard"/>) come after. Zero allocations.
    /// </summary>
    public bool Poll(Vec3 playerPos) => PollGatheringAction(playerPos) || PollInteractAction(playerPos);

    /// <summary>
    /// GatheringAction::vfunc_6 (@0x14095d4a0, actionkeyobject.cpp:2505-2527): each in-range object's name (string table 0xb
    /// by its row) counted in a CAtlMap&lt;CStringW, int&gt;, then "{name} x{count}" joined by ", " in the map's order
    /// (<see cref="Ms2.Quest.QuestLog.AtlStringMapOrder"/>), in GetActionCaption(0x634). Kept while the in-range objects
    /// stay the same, so the action key's tooltip test allocates nothing.
    /// </summary>
    public string GatheringCaption()
    {
        bool same = gatherCaptionRows.Count == gatherInRange.Count && gatherCaption != null;
        for (int i = 0; same && i < gatherInRange.Count; i++) same = gatherCaptionRows[i] == gatherInRange[i].RowId;
        if (same) return gatherCaption;
        gatherCaptionRows.Clear();
        var names = new List<string>(gatherInRange.Count);
        var counts = new Dictionary<string, int>();
        foreach (var g in gatherInRange)
        {
            gatherCaptionRows.Add(g.RowId);
            string name = host.InteractActionName(g.RowId) ?? "";
            names.Add(name);
            counts[name] = counts.TryGetValue(name, out int n) ? n + 1 : 1;
        }
        var text = new System.Text.StringBuilder();
        foreach (string name in Ms2.Quest.QuestLog.AtlStringMapOrder(names))
        {
            if (text.Length != 0) text.Append(", ");
            text.Append(ClientFormat.Format("{0} x{1}", name, counts[name]));
        }
        return gatherCaption = ActionCaption.Of(host.Common(0x634) ?? "", text.ToString());
    }
    /// <summary>
    /// The object InteractAction (key 0x12, <paramref name="billBoard"/> false) or BillBoardInteractAction (0x18) last picked,
    /// while it is still in the field (WorldService::FindProp(m_strObjectId)); null otherwise.
    /// </summary>
    public LiveInteractObject ActionPick(bool billBoard)
    {
        var pick = billBoard ? boardPick : interactPick;
        return pick != null && ByName(pick.Name) == pick ? pick : null;
    }

    /// <summary>InteractAction::vfunc_6 / BillBoardInteractAction::vfunc_6 for the picked object (<see cref="ActionCaption.Interact"/>,
    /// <see cref="ActionCaption.BillBoard"/>), kept while the object, its row and its board text stay the same.</summary>
    public string ActionPickCaption(bool billBoard)
    {
        var o = ActionPick(billBoard);
        if (o == null) return "";
        ref var c = ref billBoard ? ref boardCaption : ref interactCaption;
        if (ReferenceEquals(c.Obj, o) && c.Row == o.RowId && ReferenceEquals(c.Board, o.BoardText) && c.Text != null) return c.Text;
        string name = host.InteractActionName(o.RowId) ?? "";
        c = (o, o.RowId, o.BoardText, billBoard ? ActionCaption.BillBoard(name, o.BoardText) : ActionCaption.Interact(host.Common(0x634) ?? "", name));
        return c.Text;
    }
    (LiveInteractObject Obj, int Row, string Board, string Text) interactCaption, boardCaption;

    /// <summary>
    /// InteractAction::vfunc_3 (@0x140958cb0, actionkeyobject.cpp:1501-1509), which BillBoardInteractAction inherits: the action key
    /// manager runs it when the current action changes away from key 0x12 (0x18), Unk_ActionKeyManager::Update
    /// (@0x140952ef0, :575-588). It empties the picked object's name (m_strObjectId) when WorldService::FindProp still finds
    /// it, so the next polls find no previous pick and InteractAction::vfunc_1 (:1456-1478) hides the guild flag tooltip once
    /// instead of at every poll. Sends nothing and moves no highlight.
    /// </summary>
    public void LeaveAction(bool billBoard)
    {
        ref var pick = ref billBoard ? ref boardPick : ref interactPick;
        if (pick != null && ByName(pick.Name) == pick) pick = null;
    }

    readonly List<int> gatherCaptionRows = new();
    string gatherCaption;

    /// <summary>GatheringAction (key 4), the first of <see cref="Poll"/>; clears the polled object when it does not take
    /// the key. InteractNpcAction (key 0x11) sits between it and <see cref="PollInteractAction"/>.</summary>
    public bool PollGatheringAction(Vec3 playerPos)
    {
        polled = null;
        polledGathering = false;
        if (!PollGathering(playerPos)) return false;
        polled = gatherPick;
        polledGathering = true;
        return true;
    }

    /// <summary>InteractAction (key 0x12), the second of <see cref="Poll"/>.</summary>
    public bool PollInteractAction(Vec3 playerPos)
    {
        if (!PollAction(playerPos, ref interactPick, billBoard: false)) return false;
        polled = interactPick;
        polledGathering = false;
        return true;
    }

    /// <summary>BillBoardInteractAction (key 0x18): InteractAction::vfunc_1 with a vfunc_13 that takes kind 8 only
    /// (actionkeyobject.cpp:2591). Polled after the portal.</summary>
    public bool PollBillBoard(Vec3 playerPos)
    {
        if (!PollAction(playerPos, ref boardPick, billBoard: true)) return false;
        polled = boardPick;
        polledGathering = false;
        return true;
    }

    /// <summary>
    /// GatheringAction::vfunc_1 (@0x14095d0e0, actionkeyobject.cpp:2467-2500): every kind 6 object is highlighted when
    /// nearer than MasteryObjectInteractionDistance and vfunc_13 takes it (:2529: not restricted, a row, vfunc_7); the
    /// nearest of them is the action's object.
    /// </summary>
    bool PollGathering(Vec3 playerPos)
    {
        gatherInRange.Clear();
        gatherPick = null;
        if (!host.HasPlayer) return false;
        float limit = host.MasteryInteractionDistance;
        bool restricted = host.IsRestricted(3);
        float best = float.MaxValue;
        for (int i = 0; i < list.Count; i++)
        {
            var g = list[i];
            if (g.Kind != InteractObjectMessage.KindGathering) continue;
            float dist = Distance(playerPos, g.Position);
            bool inRange = dist < limit && !restricted && g.Row != null && IsReactable(g);
            SetVisible(g, inRange);
            if (!inRange) continue;
            gatherInRange.Add(g);
            if (dist < best) { best = dist; gatherPick = g; }
        }
        return gatherPick != null;
    }

    /// <summary>
    /// InteractAction::vfunc_1 (@0x140958120, actionkeyobject.cpp:1456-1478) with FindUsableInteractObject (@0x140958e70,
    /// :1480-1498): the nearest reactable object (FUN_141bc6090(pos, 1)) that passes the home, arena and quest checks. The
    /// previous pick hides the guild flag tooltip and loses its highlight when it changes, a new pick gains it and asks the
    /// tooltip to show (<see cref="IInteractHost.ShowFlagTooltip"/>); a pick of the wrong kind (vfunc_13: InteractAction rejects 6 and
    /// 8, the billboard action takes only 8) makes the action not apply.
    /// </summary>
    bool PollAction(Vec3 playerPos, ref LiveInteractObject pick, bool billBoard)
    {
        LiveInteractObject obj = null;
        if (host.HasPlayer && !host.IsRestricted(3))
        {
            obj = FindNearest(playerPos, skipDisabled: true);
            if (obj != null && !(CheckHomePrivilege(obj) && CheckArenaTeam(obj) && CheckQuestMask(obj))) obj = null;
        }
        // InteractAction::vfunc_1 (@0x140958120, actionkeyobject.cpp:1458-1465): the previous pick counts only while
        // WorldService::FindProp still finds it, so a pick whose object left the field neither hides the tooltip nor is unlit
        var old = pick != null && ByName(pick.Name) == pick ? pick : null;
        if (old != null && old != obj)
        {
            host.HideFlagTooltip();
            SetVisible(old, false);
        }
        if (obj == null) return false;
        bool accepts = billBoard
            ? obj.Kind == InteractObjectMessage.KindBillBoard
            : obj.Kind != InteractObjectMessage.KindGathering && obj.Kind != InteractObjectMessage.KindBillBoard;
        if (!accepts) return false;
        SetVisible(obj, true);
        pick = obj;
        host.ShowFlagTooltip(obj.Name);
        return true;
    }

    /// <summary>CInteractObject::SetVisible (@0x1413fdca0, interactobject.cpp:485-494): m_nVisible, and the entity's highlight
    /// on or off (<see cref="IInteractHost.OnHighlightChanged"/>). The client sets the entity's outline colour again on every
    /// poll; it is the same each time, so the host hears only a change. The client leaves an object without an entity alone
    /// (:487-488); here the drawn side finds nothing to outline for it.</summary>
    void SetVisible(LiveInteractObject o, bool on)
    {
        if (o.Highlighted == on) return;
        o.Highlighted = on;
        host.OnHighlightChanged(o, on);
    }

    // ---- Use & StateInteraction (0x19) -------------------------------------------------------------------------------

    /// <summary>
    /// Action-key press: InteractAction::vfunc_2 (@0x1409582b0, actionkeyobject.cpp:1532-1602) / GatheringAction::vfunc_2
    /// (:2502). Runs client gates (with client error notices), then either sends mode 0x0c immediately (reactTime == 0) or
    /// enters StateInteraction (0x8a): plays reactAni, sends mode 0x0b, starts CastingBar.
    /// </summary>
    public bool Use(Vec3 playerPos)
    {
        var obj = polled;
        if (obj == null || obj.Row == null || !host.HasPlayer) return false;
        var row = obj.Row;

        if (!CheckItemRequirement(obj))
        {
            host.SystemNotice(ClientFormat.Format(host.Common(0x7c9), host.ItemName(row.ItemCode)));
            return false;
        }
        if (!HasAnyRequiredEffect(obj))
        {
            if (row.ConditionEffects.Length == 1)
                host.SystemNotice(ClientFormat.Format(host.CommonByKey("s_interact_err_additional_effect"),
                    host.AdditionalEffectName(row.ConditionEffects[0].Id, row.ConditionEffects[0].Level)));
            else
                host.SystemNotice(host.CommonByKey("s_interact_err_additional_effect_multi"));
            return false;
        }
        if (row.PartyPortal != 0 && !host.IsPartyLeader)
        {
            host.SystemNotice(host.Common(0x893));
            return false;
        }
        if (!HasRequiredMastery(obj))
        {
            host.SystemNotice(ClientFormat.Format(host.Common(0x896),
                host.MasteryTypeName(row.MasteryType), host.MasteryGradeName(row.MasteryType, row.MasteryValue)));
            return false;
        }

        if (row.ReactTimeMs == 0)
        {
            // instant interact: actionkeyobject.cpp:1591-1600 -> CInteractObject::vfunc_10 (mode 0x0c)
            if (host.PlayerStateId == 0x10) return false;
            host.FlushPlayerState();
            if (obj.Kind == InteractObjectMessage.KindGuildPoster)
            {
                // CInteractGuildPosterObject::vfunc_10 (@0x141402dd0, interactobject.cpp:1600): the upload, no packet
                if (CanUse(obj)) host.OpenGuildPosterUpload(obj.Name, GuildPosterObjects.HousePosterId(obj));
                return false;
            }
            if (!CanUse(obj)) return false;
            host.Send(new InteractObjectCompleteRequest(obj.Name));
            return true;
        }

        // timed interact (:1574-1590): only from a state StateInteraction can follow
        if (!StateAllowsInteraction(host.PlayerStateId)) return false;
        if (host.PlayerRiding) return host.RideOffForInteract(obj.RowId, obj.Name);   // the answer enters the state (EnterAfterRideOff)
        EnterInteraction(obj, playerPos);
        return true;
    }

    /// <summary>
    /// The action-key press on a NAMED object. The client's key has no choice of object: the poll picks the nearest reactable
    /// object within ITS row's interactionDistance (WorldService::FUN_141bc6090 @0x141bc6090 via InteractAction::vfunc_1
    /// @0x140958120, or the gathering and billboard actions), and only that pick is used (InteractAction::vfunc_2
    /// @0x1409582b0, actionkeyobject.cpp:1532-1602 -> CInteractObject::vfunc_10 @0x1413fe440, interactobject.cpp:614-624). So this
    /// runs the same poll (<see cref="Poll"/>, or <see cref="PollBillBoard"/> for a billboard) and goes on to <see cref="Use"/>
    /// only when the pick is the named object; otherwise nothing is sent and <paramref name="refusal"/> says why (restricted,
    /// not reactable, out of reach with the distance and the reach, or another object takes the key). <paramref name="force"/>
    /// (off by default, debugging only) skips the poll and makes the named object the pick wherever it is: a send the client can
    /// never make, and a timed row then casts on the nearest object in reach instead (EnterInteraction picks again).
    /// </summary>
    public bool UseByName(string name, Vec3 playerPos, out string refusal, bool force = false)
    {
        refusal = null;
        var obj = ByName(name);
        if (obj == null) { refusal = "no such interact object on this field"; return false; }
        if (!force)
        {
            bool picked = obj.Kind == InteractObjectMessage.KindBillBoard ? PollBillBoard(playerPos) : Poll(playerPos);
            if (!picked || polled != obj)
            {
                refusal = WhyNotPicked(obj, playerPos, picked ? polled : null);
                return false;
            }
        }
        else
        {
            polled = obj;
            polledGathering = obj.Kind == InteractObjectMessage.KindGathering;
        }
        return Use(playerPos);
    }

    string WhyNotPicked(LiveInteractObject obj, Vec3 playerPos, LiveInteractObject other)
    {
        if (obj.Row == null) return "the object has no interact row";
        if (host.IsRestricted(3)) return "interacting is restricted right now";
        if (!IsReactable(obj)) return $"the object is not reactable (state {obj.State})";
        double dist = Distance(playerPos, obj.Position);
        double reach = obj.Kind == InteractObjectMessage.KindGathering ? host.MasteryInteractionDistance : obj.Row.InteractionDistance;
        if (dist > reach) return $"out of reach: distance {dist:0.#}, reach {reach:0.#}";
        if (other != null) return $"another object takes the key: {other.Name}";
        return "a home, arena or quest check refused it";
    }

    /// <summary>MyPC::vfunc_121 case 2 (mypc.cpp:3402-3412): the ride off answered with a RideOffActionInteract that has an object
    /// row id enters StateInteraction 0x8a with that row id and name. The object may be gone by then: nothing starts.</summary>
    public bool EnterAfterRideOff(int rowId, string name, Vec3 playerPos)
    {
        if (rowId == 0 || !host.HasPlayer) return false;
        var obj = ByName(name);
        if (obj == null || obj.Row == null) return false;
        EnterInteraction(obj, playerPos);
        return true;
    }

    /// <summary>
    /// StateInteraction::vfunc_4 sub 0x8a (stateinteractdata.cpp:244-298), entered with the picked object's row id and
    /// name. FUN_1417d25e0 (:518) plays a random reactAni of the row (none: no motion; "Object_React_A" is for a missing
    /// row only, which InteractAction never passes). The cast's object is then the nearest reactable one
    /// (FUN_141bc6090(pos, 1)); none ends the state. A gathering object sends 0x0b for every usable kind 6 object in the
    /// mastery distance (none: the state stays, with no cast); any other kind sends 0x0b only when usable (vfunc_8), and
    /// the casting bar starts either way. A held item is let go first (SendRequestCube, :264-265). CreateReactionEffect runs first (:259).
    /// </summary>
    void EnterInteraction(LiveInteractObject obj, Vec3 playerPos)
    {
        CancelCast();
        var row = obj.Row;
        CreateReactionEffect(row, playerPos);
        string anim = row.ReactAnis.Length > 0 ? row.ReactAnis[rng.Next(row.ReactAnis.Length)] : "";
        if (anim.Length > 0) host.PlayPlayerAnim(anim, loop: true);
        SetOwnState(SubInteractReact, obj.RowId, anim, obj.Name, autoFlag: false);    // StateInteractData m_nObjectId, m_strObjectId, m_nFlag=0, m_strAnim
        Held?.SendRequestCube(host.Send);     // GetHeldItem, then PC::SendRequestCube (stateinteractdata.cpp:264-265)

        var target = FindNearest(playerPos, skipDisabled: true);
        if (target == null)
        {
            host.StopPlayerInteractAnim();
            ClearOwnState();     // vfunc_59(1): the idle
            return;
        }
        castingTarget = obj;
        castingFinished = false;
        castingActive = true;
        activeGatherTargets.Clear();
        if (target.Kind == InteractObjectMessage.KindGathering)
        {
            // SendInteractObjectMode11 (@0x1417d1ed0, :432-446)
            float limit = host.MasteryInteractionDistance;
            for (int i = 0; i < list.Count; i++)
            {
                var g = list[i];
                if (g.Kind != InteractObjectMessage.KindGathering) continue;
                if (!CanUse(g)) continue;
                if (Distance(playerPos, g.Position) > limit) continue;
                activeGatherTargets.Add(g);
            }
            if (activeGatherTargets.Count == 0) return;
            if (SingleNameInteract)
            {
                // GMS2 StateInteraction::Enter (@0x140c6e620 -> @0x140c6e910) calls CInteractGatheringObject::vfunc_8 (@0x140ab2890)
                // on the single targeted node, sending u8 0x0b + str name (no count).
                if (CanUse(target)) host.Send(new InteractObjectStartRequest(target.Name));
                PlayReactAni(target);
            }
            else
            {
                var names = new string[activeGatherTargets.Count];
                for (int i = 0; i < activeGatherTargets.Count; i++) names[i] = activeGatherTargets[i].Name;
                host.Send(new InteractObjectStartRequest(names));
                for (int i = 0; i < activeGatherTargets.Count; i++) PlayReactAni(activeGatherTargets[i]);   // :437-445
            }
        }
        else
        {
            // stateinteractdata.cpp:291 calls the object's vfunc_8 with no check: CInteractObject::vfunc_8 (@0x1413fe370) sends
            // 0x0b only when vfunc_4 (CanUse) holds, and CInteractMeshObject::vfunc_8 (interactobject.cpp:828-832) plays
            // PlayReactAni after it either way
            if (CanUse(target)) host.Send(new InteractObjectStartRequest(target.Name));
            PlayReactAni(target);
        }

        // CInteractObject::vfunc_6 (@0x1413fd9b0): the action name and the row's reactTime; CInteractGatheringObject::vfunc_6
        // (@0x1414027c0, interactobject.cpp:1495-1501): the time through MasteryReduce's Apply, the caption s_action_gathering
        // with MasteryReduce's text after it
        string caption;
        uint castMs = target.Row.ReactTimeMs;
        if (target.Kind == InteractObjectMessage.KindGathering)
        {
            castMs = MasteryReduce.Apply(castMs);
            caption = host.CommonByKey("s_action_gathering") + MasteryReduce.Text(host.CommonByKey);
        }
        else caption = host.InteractActionName(target.RowId);
        castEndMs = 0;
        if (!host.StartCasting(this, caption, (int)castMs))
            castEndMs = host.NowMs + castMs;      // no bar: the cast time still runs

    }

    /// <summary>StateInteraction::CreateReactionEffect (@0x1417d22f0, stateinteractdata.cpp:488-515), run when the state 0x8a is
    /// entered (:259): the picked row's interaction effect, when the row's interaction mask holds (its own quest standing; no
    /// mask passes), at the nearest reactable object's position + (0, 0, 1) with that object's rotation. No such object or no
    /// effect: none. It is stopped when the state ends (<see cref="EndReactionEffect"/>).</summary>
    void CreateReactionEffect(InteractObjectRow row, Vec3 playerPos)
    {
        if (string.IsNullOrEmpty(row.EffectInteraction)) return;
        if (!QuestMaskTable.Check(row.MaskInteraction, questLookup)) return;
        var at = FindNearest(playerPos, skipDisabled: true);
        if (at == null) return;
        reactionUp = true;
        host.OnReactionEffect(at, row.EffectInteraction, true);
    }

    /// <summary>StateInteraction::vfunc_5 (@0x1417d1780, stateinteractdata.cpp:342-345): the state's end stops its effect.</summary>
    void EndReactionEffect()
    {
        if (!reactionUp) return;
        reactionUp = false;
        host.OnReactionEffect(null, "", false);
    }

    /// <summary>CInteractMeshObject::PlayReactAni (@0x1413ff840, interactobject.cpp:936-937), from vfunc_8 (:828-832) and from
    /// SendInteractObjectMode11 (stateinteractdata.cpp:437-445) for each object it sent: a mesh kind's row reactObjectAni.</summary>
    void PlayReactAni(LiveInteractObject o)
    {
        if (o?.Row == null || !IsMeshKind(o.Kind) || string.IsNullOrEmpty(o.Row.ReactObjectAni)) return;
        host.OnReactObjectAni(o, o.Row.ReactObjectAni);
    }

    /// <summary>The own pc's StateInteraction (0x19) for its sync records: m_n10 (0x8a the cast, 0x8b / 0x8c the gather's result,
    /// 0x8d the Auto-Gathering Badge respawn wait), 0 when the body is not in it; <see cref="OwnRow"/> and <see cref="OwnAnim"/>
    /// are StateInteractData's m_nObjectId and m_strAnim (vfunc_1 @0x1417d0cb0). The result's sub holds while its animation plays
    /// (<see cref="EndOwnResult"/>).</summary>
    public int OwnSub { get; private set; }
    public int OwnRow { get; private set; }
    public string OwnAnim { get; private set; } = "";

    void SetOwnState(int sub, int row, string anim, string objectName = "", bool autoFlag = false)
    {
        OwnSub = sub;
        OwnRow = row;
        OwnAnim = anim ?? "";
        ownObjectName = objectName ?? "";
        ownAutoFlag = autoFlag;
    }

    void ClearOwnState()
    {
        OwnSub = 0;
        OwnRow = 0;
        OwnAnim = "";
        ownObjectName = "";
        ownAutoFlag = false;
    }

    /// <summary>
    /// StateInteraction::CanUseObject (@0x1417d2880, stateinteractdata.cpp:544-562; GMS2 @0x140c6fb00) +
    /// CInteractGatheringObject::vfunc_16 (@0x141402ad0, interactobject.cpp:1535-1542):
    /// local player exists, Auto-Gathering Badge (PCGemEquip slot 9) is worn and usable, StateInteractData m_nFlag != 0,
    /// the tracked prop exists and is a gathering object (base CInteractObject::vfunc_16 returns 0),
    /// FUN_141402c90 (CanShowGatheringEffect) passes, and CMasteryTable::LimitState(recipeId) != 3. Zero allocations.
    /// </summary>
    public bool CanUseAutoGatherObject()
    {
        if (!host.HasPlayer || !host.HasAutoGatherBadge || !ownAutoFlag) return false;
        var obj = ByName(ownObjectName);
        if (obj == null || obj.Kind != InteractObjectMessage.KindGathering || obj.Row == null) return false;
        int recipeId = obj.Row.GatheringRecipeId;
        if (!host.CanShowGatheringEffect(recipeId)) return false;
        return host.GatheringLimitState(recipeId, gatherCounts) != 3;
    }

    /// <summary>StateInteraction::EndOfSequence (@0x1417d1e00, stateinteractdata.cpp:412-426; GMS2 @0x140c6f170):
    /// when a 0x8b/0x8c result animation ends, enters sub 0x8d (respawn wait) and plays idle (PlayAnimationById(0)) when
    /// <see cref="CanUseAutoGatherObject"/> holds; otherwise leaves StateInteraction to Idle. Zero allocations.</summary>
    public void EndOwnResult()
    {
        if (OwnSub is not (SubInteractSuccess or SubInteractFail)) return;
        if (CanUseAutoGatherObject())
        {
            OwnSub = SubInteractWait;
            host.StopPlayerInteractAnim();
            return;
        }
        ClearOwnState();
    }

    /// <summary>ICastingEventListener::OnCastingFinished (@0x1417d2210, stateinteractdata.cpp:467).</summary>
    public void OnCastingFinished() => castingFinished = true;

    /// <summary>ICastingEventListener::OnCastingCancelled.</summary>
    public void OnCastingCancelled()
    {
        if (!castingActive) return;
        castingActive = false;
        castingFinished = false;
        castEndMs = 0;
        castingTarget = null;
        activeGatherTargets.Clear();
        EndReactionEffect();
        host.StopPlayerInteractAnim();
        ClearOwnState();
    }

    /// <summary>
    /// Per-frame tick: gathering respawn timers (CInteractGatheringObject::vfunc_11 @0x141402750, interactobject.cpp:1481-1492),
    /// the UI objects' dialogs, the watch towers' near rule (<see cref="TickWatchTower"/>)
    /// and StateInteraction::vfunc_8 (@0x1417d18c0, stateinteractdata.cpp:353-402; GMS2 @0x140c6ed70). Zero allocations when no cast completes.
    /// </summary>
    public void Tick(Vec3 playerPos, bool playerMoved)
    {
        long now = host.NowMs;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o.Kind == InteractObjectMessage.KindGathering && o.RespawnTickMs != 0 && now >= o.RespawnTickMs)
            {
                o.RespawnTickMs = 0;
                SetState(o, 1);
            }
            else if (o.DialogId != 0) TickDialog(o, playerPos);
            else if (o.Kind == InteractObjectMessage.KindWatchTower) TickWatchTower(o, playerPos);
        }

        // StateInteraction::vfunc_8 (@0x1417d18c0, stateinteractdata.cpp:359-372; GMS2 @0x140c6edbc):
        // while waiting in sub 0x8d (Auto-Gathering Badge), re-enter sub 0x8a once the tracked node becomes usable (vfunc_4 != 0).
        if (OwnSub == SubInteractWait && ownObjectName.Length > 0)
        {
            if (playerMoved) { CancelCast(); return; }
            var waitObj = ByName(ownObjectName);
            if (waitObj == null) { CancelCast(); return; }
            if (waitObj.Row != null && Distance(playerPos, waitObj.Position) > waitObj.Row.InteractionDistance)
            {
                CancelCast();
                return;
            }
            if (CanUse(waitObj)) EnterInteraction(waitObj, playerPos);
            return;
        }

        if (!castingActive)
        {
            if (OwnSub != 0)
            {
                if (playerMoved) { CancelCast(); return; }
                var resObj = ByName(ownObjectName);
                if (resObj?.Row != null && Distance(playerPos, resObj.Position) > resObj.Row.InteractionDistance)
                    CancelCast();
            }
            return;
        }
        var obj = castingTarget;
        if (obj == null || obj.Row == null) { CancelCast(); return; }

        if (!castingFinished && castEndMs != 0 && now >= castEndMs) castingFinished = true;
        if (castingFinished)
        {
            // StateInteraction::FUN_1417d2230 (@0x1417d2230, stateinteractdata.cpp:470-485)
            CompleteCast(obj);
            return;
        }
        if (playerMoved || Distance(playerPos, obj.Position) > obj.Row.InteractionDistance)
            CancelCast();
    }

    /// <summary>CInteractUIObject::vfunc_11 (@0x1414003c0, interactobject.cpp:1059-1077): a closed dialog lets the object go;
    /// with no local player it is closed; one farther than the row's interactionDistance from the object (3D) is closed
    /// (the id is let go on the next frame, when it shows closed).</summary>
    void TickDialog(LiveInteractObject o, Vec3 playerPos)
    {
        if (host.IsDialogClosed(o.DialogId)) { o.DialogId = 0; return; }
        if (!host.HasPlayer) { host.CloseDialog(o.DialogId); return; }
        if (o.Row != null && Distance(playerPos, o.Position) > o.Row.InteractionDistance) host.CloseDialog(o.DialogId);
    }

    void CompleteCast(LiveInteractObject obj)
    {
        castingActive = false;
        castingFinished = false;
        castEndMs = 0;
        castingTarget = null;
        EndReactionEffect();
        host.StopPlayerInteractAnim();
        ClearOwnState();

        if (obj.Kind == InteractObjectMessage.KindGathering)
        {
            if (activeGatherTargets.Count > 0)
            {
                if (SingleNameInteract)
                {
                    // GMS2 StateInteraction::Complete (@0x140c6f370, loop @0x140c6f400..0x140c6f4e7): calls vfunc_10 (@0x140c6f4d5 ->
                    // CInteractObject::vfunc_10 @0x140ab1bb0) once per usable gathering node in reach (one 0x0c packet per node).
                    for (int i = 0; i < activeGatherTargets.Count; i++)
                        if (CanUse(activeGatherTargets[i]))
                            host.Send(new InteractObjectCompleteRequest(activeGatherTargets[i].Name));
                }
                else
                {
                    // SendInteractObjectMode12 (@0x1417d2070, stateinteractdata.cpp:449-464)
                    int usable = 0;
                    for (int i = 0; i < activeGatherTargets.Count; i++)
                        if (CanUse(activeGatherTargets[i])) usable++;
                    var names = new string[usable];
                    int k = 0;
                    for (int i = 0; i < activeGatherTargets.Count; i++)
                        if (CanUse(activeGatherTargets[i])) names[k++] = activeGatherTargets[i].Name;
                    host.Send(new InteractObjectCompleteRequest(names));
                }
                activeGatherTargets.Clear();
            }
        }
        else if (obj.Kind == InteractObjectMessage.KindGuildPoster)
        {
            // FUN_1417d2230 (stateinteractdata.cpp:471-485) -> CInteractGuildPosterObject::vfunc_10
            if (CanUse(obj)) host.OpenGuildPosterUpload(obj.Name, GuildPosterObjects.HousePosterId(obj));
        }
        else if (CanUse(obj))
        {
            host.Send(new InteractObjectCompleteRequest(obj.Name));
        }
        host.OnGuideTrigger(9, obj.RowId);
    }

    public void CancelCast()
    {
        if (!castingActive && OwnSub == 0) return;
        bool wasCasting = castingActive;
        castingActive = false;
        castingFinished = false;
        castEndMs = 0;
        castingTarget = null;
        activeGatherTargets.Clear();
        if (wasCasting)
        {
            host.CancelCasting();
            EndReactionEffect();
        }
        host.StopPlayerInteractAnim();
        ClearOwnState();
    }

    static float Distance(Vec3 a, Vec3 b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
