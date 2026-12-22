using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Guide;

namespace Ms2Godot.Net;

/// <summary>
/// The live session's guide (CGuideManager, FUN_1409331e0): made with the field entry, its occurrences and triggers raised
/// from the packets as the client's packet handlers raise them, its update run each frame (the client's game loop runs
/// Tick from CSceneStateGame's update), and its saved steps sent when they changed (MyPC::SendFunctionCube, mypc.cpp:2835,
/// flushed before portal/field moves in FUN_141529ae0 :3075 and at session stop / quit; a fire-and-forget, like the client's).
/// </summary>
public partial class LiveSession
{
    GuideManager guide;
    LiveGuideWorld guideWorld;

    /// <summary>The live guide; null before the field entry.</summary>
    public GuideManager Guide => guide;

    /// <summary>The guide event pane (UIGuideEvent 0x4e53) while the HUD runs it, null without it; the guide's world reads
    /// it (UpdateEntities does nothing until the pane is there and loaded, guideentity_1b.cpp).</summary>
    public IGuideEventPane GuidePane { get; set; }

    /// <summary>UIInventoryDialog::s_nAlignMode (uiinventorydialog.cpp:481): EquipWeaponTutorial's isUse while it runs, 0 otherwise;
    /// the inventory's vfunc_43 reads it at each layout.</summary>
    public int InventoryAlignMode { get; private set; }
    /// <summary>s_nUseOpenAnim (uimyinfodialog.cpp:151, @0x143af4550): the same action's flag for the my-info dialog's vfunc_43.</summary>
    public int MyInfoUseOpenAnim { get; private set; }

    /// <summary>
    /// The HUD's dialog registry (CUIService::FindObjectByName over the scene's open movies), which the guide's dialog
    /// conditions read; null before the HUD runs. The lookups are by type name — every dialog reference the guide's
    /// tables hold names the dialog by, an id always with its name.
    /// </summary>
    public Func<string, GuideDialog> FindDialogOf { get; set; }
    /// <summary>
    /// The trigger's SetVisibleUI (type 0x14, FUN_141862d30, triggerservice.cpp:707-722) over the HUD's UI objects: the state
    /// and the comma list, giving the names that found an object; empty when no HUD listens.
    /// </summary>
    public event Func<int, string, List<string>> SetVisibleUiOf;
    /// <summary>Whether the own skill state runs (the HUD's cast), for the guide's state id (<see cref="OwnCurStateId"/>).</summary>
    public Func<bool> OwnSkillStateRunsOf { get; set; }
    /// <summary>The HUD's key table (CKeyTable, GetKeyTable), which the guide's key conditions read; null before the HUD runs.</summary>
    public Func<Ms2.Ui.KeyTable> GuideKeysOf { get; set; }
    /// <summary>The keyboard's IsKeyDown(key, false, 0) over a client key code (the HUD's key map), not gated by a text field.</summary>
    public Func<int, bool> GuideKeyDownOf { get; set; }
    /// <summary>The HUD's dialog state the guide's tab and menu conditions read; null before the HUD runs.</summary>
    public IGuideHudState GuideHud { get; set; }
    /// <summary>CUIService::OpenDialog(id) and by-name open for CGuideActionOpenDialog::vfunc_3 (guideaction.cpp:377-392).</summary>
    public Action<int> OpenDialogById { get; set; }
    public Action<string> OpenDialogByName { get; set; }
    /// <summary>CGuideActionSideNpcTalk::vfunc_3 (guideaction.cpp:1379-1393): a guide event's side NPC talk for the HUD's
    /// UISidePopupTalk (0x4f57); nothing shows while no HUD listens, as the client's without the UI object.</summary>
    public event Action<GuideSideTalk> GuideSideTalkRequested;

    /// <summary>The guide's field data (WorldService::GetFieldData) of a field id, kept for the last id asked: the guide asks each tick.</summary>
    Ms2.Formats.World.FieldData GuideFieldData(int id)
    {
        if (id != guideFieldId)
        {
            guideFieldId = id;
            try { guideField = Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id); }
            catch (Exception) { guideField = null; }
        }
        return guideField;
    }
    /// <summary>The item table reads the guide's item conditions pass on, made once per HUD (a tick allocates no delegate).</summary>
    void CacheGuideItemFuncs(IGuideHudState hud)
    {
        if (guideItemHud == hud) return;
        guideItemHud = hud;
        guideItemType = hud.ItemType;
        guideItemIconCode = hud.ItemIconCode;
        guideItemMesh = hud.ItemHasCubeTextureMesh;
    }
    Func<int, int> GuideItemTypeOf(IGuideHudState hud) { CacheGuideItemFuncs(hud); return guideItemType; }
    Func<int, int> GuideItemIconCodeOf(IGuideHudState hud) { CacheGuideItemFuncs(hud); return guideItemIconCode; }
    IGuideHudState guideItemHud;
    Func<int, int> guideItemType;
    Func<int, int> guideItemIconCode;
    Func<int, bool> guideItemMesh;
    int guideFieldId = int.MinValue;
    Ms2.Formats.World.FieldData guideField;

    /// <summary>CItem::FUN_140528980 (@0x140528980, item.cpp:1717-1738): expiry check including pet, maid, and music score rules.</summary>
    bool GuideItemValid(EquipItem it)
    {
        if (it == null) return false;
        long now = GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Ms2.Ui.Hud.InstrumentManager.IsValidRecord(it, GuideHud?.GuideItemData(it.Id) ?? ItemDataOf(it.Id), now);
    }

    /// <summary>CGuideManager's UIItemEventListener slots (vfunc_2 @0x14138e940, vfunc_3 @0x14138ea00, vfunc_4/5
    /// @0x14138ead0/@0x14138ea70, guideentity_1b.cpp:1001-1042): subscribed once on <see cref="Items"/> at startup.</summary>
    void WireGuideItemListeners()
    {
        Items.Added += it => guide?.OnItemAdded(it.Id, GuideItemValid(it));
        Items.Removed += (it, _) => guide?.OnItemRemoved(GuideItemValid(it));
        Items.Updated += it => guide?.OnItemChanged(GuideItemValid(it));
    }

    void StartGuide()
    {
        if (guide != null) return;
        try
        {
            guideWorld = new LiveGuideWorld(this);
            guide = new GuideManager(guideWorld);
            guide.Load(GuideTable.Load(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)));
            GuideManager.Current = guide;
            // MS2_GUIDE_DEBUG=1: the manager's debug log (m_nDebug, CGuideManager::ToggleDebug @0x14138d460) from the start: every trigger, open and close
            guide.Debug = TestHooks.Env(Hook.GUIDE_DEBUG) == "1";
            GD.Print($"live: guide {guide.EntityCount} events");
        }
        catch (Exception e) { GD.PushWarning($"live: guide tables unavailable ({e.Message})"); guide = null; guideWorld = null; }
    }

    string guideStatusShown;
    ulong guideStatusAt;

    /// <summary>Why the guide is idle: the pane missing or not loaded, no player; printed when it changes, at most every 2 s,
    /// so a log shows whether the guide ever ran (UpdateEntities waits on all three).</summary>
    void LogGuideStatus()
    {
        if (guide == null || Time.GetTicksMsec() - guideStatusAt < 2000) return;
        guideStatusAt = Time.GetTicksMsec();
        string now = $"pane {(GuidePane == null ? "missing" : GuidePane.Loaded ? "loaded" : "loading")}, player {(Me.User != null && player != null && GodotObject.IsInstanceValid(player) ? "bound" : "not bound")}, field {FieldId}";
        if (now == guideStatusShown) return;
        guideStatusShown = now;
        GD.Print("live: guide status: " + now);
    }

    void StopGuide()
    {
        if (guide == null) return;
        SendGuideStates();
        if (GuideManager.Current == guide) GuideManager.Current = null;
        guideWorld?.ClearCamera();
        guideWorld = null;
        guide = null;
    }

    /// <summary>Drops the guide world's cached Field/FieldTriggers/GuideCameraPort references on field leave/build
    /// (worldservice_1.cpp:3320, :3353; networkservice.cpp:953).</summary>
    void ClearGuideCamera() => guideWorld?.ClearCamera();

    /// <summary>MyPC::SendFunctionCube's guide part (mypc.cpp:2835): the saved steps when they changed since the last
    /// send. The client sends them before a portal move request (MyPC FUN_141529ae0, mypc.cpp:3075) and in
    /// SendRequestQuit / SendRequestQuitAndDisconnect (networkservice.cpp:503 / :509), always as a fire-and-forget send
    /// (FUN_140710590), never a wait; the teardown's is the quit analogue.</summary>
    void SendGuideStates()
    {
        if (guide == null || !guide.StateChanged || game == null) return;
        Send(guide.SendStates());
    }

    /// <summary>
    /// The guide's occurrences and triggers of one packet the session read (the client's handlers raise them,
    /// <see cref="GuideQuests"/>), with the field's portal registry for the summon portal.
    /// </summary>
    void GuideOnQuest(QuestMessage q, bool existedBefore)
    {
        if (guide == null) return;
        GuideQuests.OnQuest(guide, q, Quests, existedBefore, TargetPortalExists);
    }

    /// <summary>WorldService::FUN_141bc2800 (@0x141bc2800, worldservice_1.cpp:4003): whether the current field's portal
    /// registry (<see cref="Portals"/>, m_350 — both xblock-bound and server-added runtime portals) holds the portal of
    /// <paramref name="id"/>, the check the summon portal's guide trigger asks (questmanager_2.cpp:1129).</summary>
    bool TargetPortalExists(int id) => FieldPortalPose(id) != null;

    Func<int, (Ms2.Formats.Model.Vec3 Position, Ms2.Formats.Model.Vec3 Rotation)?> xblockPortalPose;

    (Ms2.Formats.Model.Vec3 Position, Ms2.Formats.Model.Vec3 Rotation)? XblockPortalPose(int id) =>
        GetTree().GetFirstNodeInGroup(Ms2Godot.World.FieldContents.Group) is Ms2Godot.World.FieldContents { Portals: { } fc }
        && fc.ById(id) is { } p
            ? (p.Position, p.Entity?.RotationDeg ?? default) : null;

    /// <summary>WorldService::FUN_141bc2800 (@0x141bc2800, worldservice_1.cpp:4003): the portal's position and rotation
    /// from <see cref="Portals"/> when attached (detecting server-added runtime portals, mode-3 moves and mode-1
    /// removals), falling back to xblock portals only when no attached live registry is present.</summary>
    (Ms2.Formats.Model.Vec3 Position, Ms2.Formats.Model.Vec3 Rotation)? FieldPortalPose(int id) =>
        Ms2.Ui.LivePortals.ResolvePose(Portals, id, xblockPortalPose ??= XblockPortalPose);

    readonly Ms2.Net.Replay.PortalSummonRequest portalSummon = new();

    uint? portalSummonTime;

    /// <summary>The summon portal's time constant, read once: the callers are every npc sync block, which must not take the PackSet lock
    /// and a constants lookup each time. The default stands in (and is not kept) until the constants table is there.</summary>
    uint PortalSummonTime()
    {
        if (portalSummonTime is { } t) return t;
        if (Constants() is not { } c) return Ms2.Net.Replay.PortalSummonRequest.DefaultTime;
        return (portalSummonTime = c.UInt(Ms2.Net.Replay.PortalSummonRequest.TimeKey, Ms2.Net.Replay.PortalSummonRequest.DefaultTime)).Value;
    }

    /// <summary>CQuestManager::GetTargetObjectPosition while IsPortalSummonRequestActive (questmanager_2.cpp:1644-1662): the target portal's
    /// client position; null when the request is over, the field has no such portal, or its position is zero (the npc's look then does nothing).</summary>
    System.Numerics.Vector3? PortalSummonTargetPosition()
    {
        if (portalSummon.Tick == 0 || GameSession is not { } gs) return null;
        uint time = PortalSummonTime();
        portalSummon.Expire(gs.ElapsedMs, time);
        if (!portalSummon.Active(gs.ServerTick, time) || FieldPortalPose(portalSummon.Target) is not { } portal) return null;
        var p = portal.Position;
        return p.X == 0f && p.Y == 0f && p.Z == 0f ? null : new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z);
    }

    /// <summary>CQuestManager::OnQuest mode 0x12 (questmanager_2.cpp:1125-1141): the common resource's portal effect, once, at the target
    /// portal (<see cref="QuestSummonPortalEffect"/>); no portal in the field, no effect.</summary>
    void SpawnQuestSummonPortalEffect(int targetObject)
    {
        if (remote == null || FieldPortalPose(targetObject) is not { } portal) return;
        string path = CommonEffectPath(QuestSummonPortalEffect.CommonKey);
        if (string.IsNullOrEmpty(path)) return;
        var xf = QuestSummonPortalEffect.Placement(portal.Position, portal.Rotation);
        if (LiveCheck) GD.Print($"live: quest summon portal {targetObject} effect at {xf.T.X:0.0} {xf.T.Y:0.0} {xf.T.Z:0.0}");
        remote.InsertEffectAt(path, xf, Ms2.Audio.SoundMusicEffectState.CasterSystem);
    }

    /// <summary>
    /// What the guide reads from the live session. The scene is the game scene (0x620000c) once the field is entered;
    /// the guide event pane (UIGuideEvent 0x4e53) is the HUD's, so an event takes a step only while the field's HUD runs.
    /// GuideConditionReadSweepTests checks that every read the game files' guide conditions make is overridden here.
    /// </summary>
    sealed class LiveGuideWorld : GuideWorld
    {
        readonly LiveSession s;

        public LiveGuideWorld(LiveSession s) => this.s = s;

        public override long ServerTime => s.GameSession?.ServerTime ?? base.ServerTime;
        public override int SceneId => s.fieldEntry.Answered ? 0x620000c : 0;
        /// <summary>GFxSceneService::GetSubSceneId: the HUD's layer state (talk, cut scene, beauty shop and the like), the field's
        /// 0x620001d otherwise; 0 before the field is entered. <see cref="GuideConditions"/>' gameScene and input conditions, the guide's talk
        /// and cut scene holds (guideentity_1b.cpp:357-360, :414-415) and the HUD's own sub scene reads go through it.</summary>
        public override int SubSceneId => s.fieldEntry.Answered ? Ms2Godot.Ui.MovieLayerHost.Layers.CurrentSubScene : 0;
        /// <summary>FindCutSceneMovie(0x4e7e)'s loaded/playing test (FUN_1419102c0, uicutscenemovie.cpp:435-438).</summary>
        public override bool CutScenePlaying => s.Movie.IsPlaying;
        /// <summary>FindCutSceneCinematic(0x4e52): the session's pane model; the HUD makes its movie when the sub scene is entered.
        /// SequenceCamera's SetSubScene, cinematic start and skip listener go through it (<see cref="GuideWorld.SetSubScene"/>).</summary>
        public override Ms2.Ui.Hud.CutSceneCinematic Cinematic => s.Cinematic;
        /// <summary>GetGamepadState(CGameOption)'s Use byte: 1 with the game pad option on.</summary>
        public override int GamepadState => Ms2.Ui.KeyTable.GamepadInUse ? 1 : 0;
        public override string ActionKeyName(int action, int priority) => Ms2.Ui.KeyTable.Game?.GetActionKeyName(action, priority) ?? "";
        public override string CommonString(int id) => Ms2.Formats.Text.CommonStringIds.Key(id) is { } k ? Ms2.Ui.Hud.MessageBoxData.CommonByKey(k) ?? "" : "";
        public override IGuideEventPane Pane => s.GuidePane;
        /// <summary>The option store's "show tip text" switch (CGameOption's interface block), read each update as the client's
        /// UpdateEntities does (guideentity_1b.cpp:383): off, only the forced guide events run.</summary>
        public override int GuideMode => ModeOf(Ms2Godot.GameOptions.Current?.InterfaceOption);
        /// <summary>The HUD's dialog registry (its FindDialogOf); the base's null leaves the dialog conditions off,
        /// as the client's while no dialog object is there.</summary>
        public override GuideDialog FindDialog(string name) => s.FindDialogOf?.Invoke(name);
        public override void SmartRecommend(int code) => s.OnSmartRecommendRequested(code);
        public override void ShowSideNpcTalk(GuideSideTalk talk)
        {
            if (LiveCheck) GD.Print($"live: guide side talk script {string.Join(",", talk.ScriptIds)} illust {talk.Illust} {(s.GuideSideTalkRequested != null ? "shown" : "no HUD")}");
            s.GuideSideTalkRequested?.Invoke(talk);
        }
        /// <summary>CGuideActionGameMenuLimit::vfunc_3 (@0x141385ff0, guideaction.cpp:1306-1315): the HUD's game menu and
        /// gamepad menu, each when there is one, get SetMenuEnable.</summary>
        public override void SetMenuEnable(int menuId, int enable)
        {
            s.GuideHud?.SetGuideMenuEnable(menuId, enable);
            if (LiveCheck) GD.Print($"live: guide menu limit {menuId} {enable}: {s.GuideHud?.GuideMenuState(menuId) ?? "no HUD"}");
        }
        /// <summary>UIInventoryDialog::SetAlignMode (@0x141999d20).</summary>
        public override void SetInventoryTutorial(int mode) => s.InventoryAlignMode = mode;
        /// <summary>SetUseOpenAnim (@0x141a5d0a0).</summary>
        public override void SetUseOpenAnim(int n) => s.MyInfoUseOpenAnim = n;

        static readonly Ms2Godot.World.GuideCameraPort NoCamera = new(null, null);
        Field camField;
        Ms2Godot.World.FieldTriggers camTriggers;
        Ms2Godot.World.GuideCameraPort camPort;

        internal void ClearCamera() { camField = null; camTriggers = null; camPort = null; }

        // Separate helper so the lambda capturing f does not hoist a display class into Camera.get's fast path.
        static Ms2Godot.World.GuideCameraPort MakeCameraPort(Field f, Ms2Godot.World.FieldTriggers t) =>
            new(t, () => f.CameraModeType, f.ResetTriggerCamera);

        /// <summary>The field's trigger objects and camera manager as SequenceCamera uses them (<see cref="Ms2Godot.World.GuideCameraPort"/>):
        /// cached per field so polling CameraMode allocates nothing; the mode type is CameraMgr::GetModeType, which the action waits on to return to 2.</summary>
        Ms2Godot.World.GuideCameraPort Camera
        {
            get
            {
                var f = s.triggerField;
                if (f == null || !GodotObject.IsInstanceValid(f)) { camField = null; camTriggers = null; camPort = null; return NoCamera; }
                var t = f.Triggers;
                if (!ReferenceEquals(camField, f) || !ReferenceEquals(camTriggers, t))
                {
                    camField = f;
                    camTriggers = t;
                    camPort = MakeCameraPort(f, t);
                }
                return camPort;
            }
        }
        public override int CameraMode => Camera.ModeType;
        public override void CameraInterpolation(float time) => Camera.Reset(time);
        public override void QueueCameraSteps(IReadOnlyList<int> cameraIds) => Camera.QueueSteps(cameraIds);
        public override void GuideLog(string text) => GD.Print(text);
        public override void Send(Ms2.Net.Wire.IOutPacket packet) { GD.Print($"live: guide sends {packet.GetType().Name}{(packet is Ms2.Net.Packets.GuideServerTriggerEvent t ? " " + t.EventId : "")}"); s.Send(packet); }

        /// <summary>CMyCharacter::GetDungeonEnterState: the stored state (0 for an unnamed id) once the server sent the table, else unknown as before.</summary>
        public override int DungeonEnterState(int dungeonId) => s.DungeonEnterStatesKnown ? s.DungeonEnterStateOf(dungeonId) : base.DungeonEnterState(dungeonId);

        /// <summary>The own PC is in the field: bound, alive as an object and in the tree. The map unload's StopAndUpdate
        /// runs from the field's TreeExiting, which Godot emits after the field's children left the tree; on a field change
        /// the PC is dropped before that (SetMyPC(0), <see cref="DropOwnPc"/>), but when the process quits it is still bound,
        /// and its position (a global transform) cannot be read out of the tree.</summary>
        public override bool HasPlayer => s.Me.User != null && s.player != null && GodotObject.IsInstanceValid(s.player) && s.player.IsInsideTree();
        /// <summary>The field's RegionSkills node, the effect service the guide's cube effects go through.</summary>
        public override Ms2.Formats.World.IRegionSkillEffects Effects => s.FieldEffects;

        /// <summary>The player's field position: Godot (x, y, z) is the field's (x, -z, y).</summary>
        public override System.Numerics.Vector3 PlayerPosition
        {
            get
            {
                if (!HasPlayer) return System.Numerics.Vector3.Zero;
                var p = s.player.GlobalPosition;
                return new System.Numerics.Vector3(p.X, -p.Z, p.Y);
            }
        }

        public override bool Dead => s.Me.Dead;
        /// <summary>Input (unit_1413a6580.cpp:108) and ActionInput (:162): the keyboard's IsKeyDown(key, false, 0).</summary>
        public override bool IsKeyDown(int key) => s.GuideKeyDownOf?.Invoke(key) ?? false;
        /// <summary>Next (unit_1413a7bc0.cpp:83): CInputKeyHandler::IsActionKeyDown(action, false, 0), a key the key table binds
        /// to the action is down (CKeyTable::IsActionKeyDown, keytable.cpp:1037).</summary>
        public override bool IsActionKeyDown(int action) =>
            s.GuideKeysOf?.Invoke() is { } k && s.GuideKeyDownOf is { } down && k.IsActionKeyDown(action, down);
        /// <summary>ActionInput (unit_1413a6580.cpp:159, :168): CKeyTable::FindKeyByActionAndPriority.</summary>
        public override int FindKeyByActionAndPriority(int action, int priority) => s.GuideKeysOf?.Invoke()?.FindKeyByActionAndPriority(action, priority) ?? 0;
        /// <summary>ActionInput (unit_1413a6580.cpp:165): CKeyTable::GetPairKey.</summary>
        public override bool GetPairKey(int key, out int pair) => Ms2.Ui.KeyTable.GetPairKey(key, out pair);
        /// <summary>DAT_143ab2890, which FieldId reads (unit_1413a9a50.cpp:92): set by OnGameToGame (networkservice.cpp:952),
        /// cleared by the next OnRequestFieldEnter (scenestategame.cpp:2351); the session's GameToGame flag.</summary>
        public override bool Migrating => s.Migrating;
        /// <summary>PC::IsCubeMode1 (pc.cpp:1848), ConstructMode's read (unit_1413a7bc0.cpp:258): cube mode 1, building.</summary>
        public override bool CubeMode => s.CubeCraft.CubeMode == 1;
        /// <summary>GetUGCCubePalette()->GetSelectedItemId(): the session's one selection (<see cref="CubeSelection"/>).</summary>
        public override int CubePaletteSelection => s.CubeSelection.ItemId;
        /// <summary>EquipSkill (unit_1413a8370.cpp:130): CKeyTable::FindQuickSlotBySkillAndItemUid(skill, 0) on the current page.</summary>
        public override int FindQuickSlotBySkill(int skillId) => s.KeyTable.FindQuickSlotBySkillAndItemUid(skillId, 0);
        /// <summary>ExistShortcut (unit_1413a9df0.cpp:361): CKeyTable::GetQuickSlotSkillId (keytable.cpp:1478), the skill in
        /// the slot of the current page, 0 when the page or the slot holds none.</summary>
        public override int QuickSlotSkill(int slot) => s.KeyTable.Entry(s.KeyTable.CurrentPage, slot).SkillId;
        /// <summary>ExistItem (unit_1413a8370.cpp:400): Unk_Inventory::HasItemCount (inventory.cpp:731), the count of any rarity, the items the character can use (FUN_140a5f180).</summary>
        public override bool HasItemCount(int itemId, int count) => s.ItemCount(itemId, 0) >= count;
        /// <summary>ExistItem (unit_1413a8370.cpp:402): Unk_Inventory::HasItemOfType (@0x140a60ad0, inventory.cpp:1010).</summary>
        public override bool HasItemOfType(int itemType) =>
            s.GuideHud is { } hud && s.Items.HasItemOfType(itemType, s.GuideItemTypeOf(hud), ServerTime);
        /// <summary>ExistItem (unit_1413a8370.cpp:404): Unk_Inventory::HasItemWithIconCode (@0x140a60d70, inventory.cpp:1037).</summary>
        public override bool HasItemWithIconCode(int iconCode) =>
            s.GuideHud is { } hud && s.Items.HasItemWithIconCode(iconCode, s.GuideItemIconCodeOf(hud), ServerTime);
        /// <summary>CGuideManager::vfunc_2 (@0x14138e940, guideentity_1b.cpp:1008): CItemData::GetIconCode for AddItemByIconType.</summary>
        public override int IconCodeOf(int itemId) => s.GuideHud?.ItemIconCode(itemId) ?? ItemDataOf(itemId)?.IconCode ?? 0;
        /// <summary>HasMoney (unit_1413a9df0_2.cpp:229-256): meso (0), merat (1), karma (2), honor (3), lu (4), and token globals 5-8.</summary>
        public override long Balance(int moneyType) => s.Me.GuideBalance(moneyType);
        /// <summary>HasStatPoint (unit_1413a9df0_2.cpp:699-705): the stat point manager's GetRemaining, none without the player.</summary>
        public override int? StatPointsLeft => HasPlayer ? s.Me.StatPoints.Remaining : null;
        /// <summary>Title (unit_1413a9df0.cpp:745): the count of the title list DAT_143ab3268 (UserEnv titles, scenestategame.cpp:4427-4442).</summary>
        public override int TitleCount => s.Me.Titles.Count;
        /// <summary>CGuideConditionInventoryTab::vfunc_3 (unit_1413a76f0.cpp:135): UIInventoryDialog 0x4e2d shown (vfunc_55 == 0), its GetSelectedTab.</summary>
        public override int? InventoryTab => s.GuideHud?.InventoryTab;
        /// <summary>CGuideConditionCanObserveMode::vfunc_3 (unit_1413a9df0.cpp:404-410): UIPartyDialog::IsObserveModeAvailable.</summary>
        public override bool? CanObserveMode => s.GuideHud?.CanObserveMode;
        /// <summary>CGuideConditionChatEmoticon::vfunc_3 (unit_1413a9df0_2.cpp:993-996): UIChatEmoticonDialog +0x178 non-empty.</summary>
        public override bool? ChatEmoticonFlag => s.GuideHud?.ChatEmoticonFlag;
        /// <summary>CGuideConditionMasteryMainTabIndex / SubTabIndex::vfunc_3 (unit_1413a9df0_2.cpp:572, 590): UIMasteryDialog 0x4f1e, its tab indexes.</summary>
        public override int? MasteryMainTab => s.GuideHud?.MasteryMainTab;
        public override int? MasterySubTab => s.GuideHud?.MasterySubTab;
        /// <summary>CGuideConditionMentoringPage::vfunc_3 (unit_1413a9df0_2.cpp:726-741): UIMentoringDialog 0x4f4b open and showing page.</summary>
        public override bool MentoringPageShown(string page) => s.GuideHud?.MentoringPageShown(page) ?? false;
        /// <summary>CGuideConditionPlayInstrumentHasSelectItem / TabIndex::vfunc_3 (unit_1413a9df0_2.cpp:614-641): UIPlayInstrumentDialog 0x4eec.</summary>
        public override bool? InstrumentHasScore => s.GuideHud?.InstrumentHasScore;
        public override int? InstrumentTab => s.GuideHud?.InstrumentTab;
        /// <summary>CGuideConditionPosition::vfunc_3 (unit_1413a6e30.cpp:185-186): GetConstructionGuide() and GetActiveCubeCraft()->GetPtCell().</summary>
        public override System.Numerics.Vector3? ConstructionCell =>
            !s.Me.Dead && s.CubeCraft.InCubeMode && s.CubeCraft.Guide != null && s.CubeCraft.Current is { } craft ? craft.Cell : null;
        /// <summary>CGuideConditionPetSummon::vfunc_3 (PCBase m_nUidB78 != 0): whether the local player has a summoned pet.</summary>
        public override bool PetSummoned => s.SummonedPetUid != 0;
        /// <summary>CGuideConditionGuildPvpPeriod::vfunc_3 (unit_1413a9df0_2.cpp:295-298): CGuildInfo::GetSeason()->FUN_1404c6160().</summary>
        public override bool GuildPvpSeason => s.Guilds.IsInPvpSeason();
        /// <summary>CGuideConditionMeratMarketSale::vfunc_3 (unit_1413a9df0_2.cpp:347-357): CMeratMarketMan::GetEarliestSaleEnd().</summary>
        public override long? EarliestSaleEnd => s.MeratHeld.EarliestSaleEnd;
        /// <summary>CGuideConditionMenuExpand::vfunc_3 (unit_1413a9df0_2.cpp:519): UIGameMenuDialog 0x4e28's IsMenuExpanded(name).</summary>
        public override bool? MenuExpanded(string name) => s.GuideHud?.MenuExpanded(name);
        /// <summary>CGuideActionMinimapMaximize::vfunc_3 (guideaction.cpp:331): the minimap's guide hold and OnTabKeyDown / OnTabKeyUp.</summary>
        public override void SetMinimapMaximized(bool on) => s.GuideHud?.SetMinimapMaximized(on);
        /// <summary>CGuideConditionHomeMode::vfunc_3 (unit_1413a9df0_2.cpp:909): CubeMapInformationService::FUN_1410c3650, the plot mode f330.</summary>
        public override int HouseMode => s.CubeMap.PlotMode;
        /// <summary>CGuideConditionIsMyHome::vfunc_3 (unit_1413a8370.cpp:185): FUN_1410d5640 (HomeOptionRows.CanChange).</summary>
        public override bool IsMyHome => s.FieldId is int id
            && Ms2.Ui.HomeOptionRows.CanChange(s.GuideFieldData(id)?.MapType == 3, s.CubeMap.PlotMode == 1, s.CubeMap.Owner, s.OwnAccountId);
        /// <summary>CGuideConditionContinentCode::vfunc_3 (unit_1413a9df0.cpp:115): WorldService::GetFieldData's GetContinentCode; null without it.</summary>
        /// <summary>CGuideConditionCountItem::vfunc_3 (unit_1413a8370.cpp:449): the inventory's FUN_140a60c20(type).</summary>
        public override int CountItemsOfType(int itemType) =>
            s.GuideHud is { } hud ? s.Items.CountOfType(itemType, s.GuideItemTypeOf(hud), ServerTime) : 0;
        /// <summary>CGuideConditionDesignItem::vfunc_3 (unit_1413a8370.cpp:332) over the inventory's items.</summary>
        public override bool HasManufacture => s.Maids.HasManufacture;   // CManufactureManager::FUN_140d513c0
        public override bool HasDesignItem(int itemType) =>
            s.GuideHud is { } hud && s.Items.HasDesignItem(itemType, s.GuideItemTypeOf(hud), s.guideItemMesh, ServerTime);
        public override int? ContinentCode => s.FieldId is int id ? s.GuideFieldData(id)?.ContinentCode : null;
        /// <summary>CGuideConditionBattleState::vfunc_3 (unit_1413a9df0_2.cpp:446): PCBase::vfunc_65 (pcbase.cpp:1286), the emotion
        /// SetEmotion keeps (OnUserBattle and the add user's battle byte).</summary>
        public override bool InBattle => s.SelfInBattle;
        /// <summary>CGuideConditionAchieveExistTrophy::vfunc_3 (unit_1413a9df0.cpp:233): CAchieveManager::HasCompletedOfType.</summary>
        public override bool HasTrophyOfType(int? type) => s.Achieves.HasCompletedOfType(type);
        /// <summary>CGuideConditionRealEstateExpireDays::vfunc_3 (unit_1413a9df0_2.cpp:313): MyPC::GetUGCMapInfo's i64 at +0x30
        /// (Unk_G9Rec m_nExpire, a CMsTime), the field ResponseCube 0x14 reads as HomeExpiry; null without the info.</summary>
        public override long? UgcMapExpire => s.Home.Info is { } info ? info.HomeExpiry : null;
        public override int FieldId => s.FieldId ?? 0;
        public override int JobGroup => s.Me.User?.JobCode ?? 0;
        /// <summary>PC::GetSubJob (pc.cpp:1275, the job system m_spJobFB8): the user block's job, which the own Job packets write.</summary>
        public override int SubJob => s.Me.User?.Job ?? 0;
        public override int Level => s.Me.User?.Level ?? 0;
        /// <summary>MyPC::GetCurStateId (CStateCondition): the client's state id as <see cref="OwnCurStateId"/> gives it, 1 while
        /// the body stands, not the last state the server set.</summary>
        public override int PlayerState => s.OwnCurStateId(s.OwnSkillStateRunsOf?.Invoke() ?? false);

        /// <summary>
        /// CEquipment::GetItemAt(FUN_1405451c0(slot name), layer) (equipment.cpp:806): the item at the slot's layer, null
        /// when the slot is empty or the name is not a slot. Layers 0 and 1 are the worn gear (by the item's worn layer),
        /// 2 the second outfit. Valid is CItem::FUN_140528980 (@0x140528980, item.cpp:1717-1738) including its pet, maid and
        /// music score rules (<see cref="Ms2.Ui.Hud.InstrumentManager.IsValidRecord"/>).
        /// </summary>
        public override GuideEquipSlot? Equip(string slotName, int slotType)
        {
            if (!Enum.TryParse<EquipSlot>(slotName, out var slot) || slot == EquipSlot.Unknown) return null;
            var list = slotType == 2 ? s.Me.Outfit2 : s.Me.Equips;
            if (list == null) return null;
            foreach (var it in list)
            {
                if (it.Slot != slot) continue;
                if (slotType != 2 && (WornLayer(it.Id) ?? 0) != slotType) continue;
                long now = ServerTime;
                return new GuideEquipSlot(it.Id, Ms2.Ui.Hud.InstrumentManager.IsValidRecord(it, s.GuideHud?.GuideItemData(it.Id), now));
            }
            return null;
        }

        /// <summary>CQuestManagerCommon::IsQuestRewarded (questdata.cpp:419): CQuest::IsRewarded, state 2.</summary>
        public override bool IsQuestRewarded(int questId) => s.Quests.Get(questId)?.State == 2;
        /// <summary>IsQuestActive (questdata.cpp:427): CQuest::IsActive, state 1.</summary>
        public override bool IsQuestActive(int questId) => s.Quests.Get(questId)?.State == 1;

        // the guide reads per tick: the data folder and its pack set are looked up only when the table is not the one held
        static QuestTable QuestRows() => TextTables.Quests.TryGet(GameOptions.StringLanguage, out var held) ? held
            : Ms2Godot.World.NpcTalk.ClientQuests(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir));

        /// <summary>IsQuestComplete (questdata.cpp:435): CQuest::IsComplete, the goals met by the progress.</summary>
        public override bool IsQuestComplete(int questId)
        {
            var q = s.Quests.Get(questId);
            if (q == null) return false;
            QuestData data;
            try { data = QuestRows().Quest(q.Id); }
            catch (Exception e) { GD.Print($"live: quest data unavailable ({e.Message})"); return false; }
            return data != null && QuestRules.IsComplete(data, q.State, q.Progress);
        }

        public override bool? NearestInteractableUsable
        {
            get
            {
                if (!HasPlayer || s.InteractObjects == null) return null;
                var p = PlayerPosition;
                return s.InteractObjects.NearestUsable(new Ms2.Formats.Model.Vec3(p.X, p.Y, p.Z));
            }
        }

        public override (float Distance, int State)? InteractObject(int interactId)
        {
            if (!HasPlayer || s.InteractObjects == null) return null;
            var p = PlayerPosition;
            return s.InteractObjects.NearestOfRow(new Ms2.Formats.Model.Vec3(p.X, p.Y, p.Z), interactId);
        }

        /// <summary>CGuideActionOpenDialog::vfunc_3 (@0x141383070, guideaction.cpp:379-391): CUIService::OpenDialog(id) or open closed dialog by name.</summary>
        public override void OpenDialog(int id) => s.OpenDialogById?.Invoke(id);
        /// <summary>The dialogs are built when first opened, so a closed one is not found: <see cref="GuideWorld.OpenDialog(string)"/> asks the HUD to open it by name.</summary>
        protected override void OpenClosedDialog(string name) => s.OpenDialogByName?.Invoke(name);
    }
}

/// <summary>The HUD's side of the guide's dialog reads (CUIService::FindObject of the dialog's id, as each condition asks it).</summary>
public interface IGuideHudState
{
    /// <summary>UIInventoryDialog's GetSelectedTab (m_194) while it is shown; null otherwise.</summary>
    int? InventoryTab { get; }
    /// <summary>UIPartyDialog::IsObserveModeAvailable; null when no party dialog exists.</summary>
    bool? CanObserveMode { get; }
    /// <summary>UIChatEmoticonDialog +0x178 m_setNewGroups non-empty; null when no dialog exists.</summary>
    bool? ChatEmoticonFlag { get; }
    /// <summary>UIMasteryDialog's GetMainTabIndex / GetSubTabIndex (-1 without its movie); null without the dialog.</summary>
    int? MasteryMainTab { get; }
    int? MasterySubTab { get; }
    /// <summary>UIMentoringDialog (0x4f4b) is open and its active page matches <paramref name="page"/>.</summary>
    bool MentoringPageShown(string page);
    /// <summary>UIPlayInstrumentDialog (0x4eec): HasAnyScore / GetSelectedTabIndex; null when no dialog exists.</summary>
    bool? InstrumentHasScore { get; }
    int? InstrumentTab { get; }
    /// <summary>UIGameMenuDialog's IsMenuExpanded(name); null without the dialog.</summary>
    bool? MenuExpanded(string name);
    /// <summary>The guide's GameMenuLimit: SetMenuEnable on the game menu (0x4e28) and the gamepad menu (0x4f63), each when there
    /// is one, with the action's raw enabled value.</summary>
    void SetGuideMenuEnable(int menuId, int enable);
    /// <summary>The kept enable state of a menu entry on the game menu and the gamepad menu, for the live log.</summary>
    string GuideMenuState(int menuId);
    /// <summary>The minimap's guide hold (UIMinimapDialog::FUN_141a3ad80) with OnTabKeyDown or OnTabKeyUp; nothing without the minimap.</summary>
    void SetMinimapMaximized(bool on);
    /// <summary>The item table's record, type, icon code and cube texture mesh of an item id (null, 0, 0 and false for an unknown id).</summary>
    Ms2.Ui.Items.ItemData GuideItemData(int itemId);
    int ItemType(int itemId);
    int ItemIconCode(int itemId);
    bool ItemHasCubeTextureMesh(int itemId);
}
