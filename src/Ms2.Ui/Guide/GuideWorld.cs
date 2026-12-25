using System.Numerics;
using Ms2.Net.Wire;

namespace Ms2.Ui.Guide;

/// <summary>
/// What the guide reads from and does to the rest of the client: the singletons the conditions and actions of
/// client/ms2/guideentity_9.cpp, unnamed/unit_1413a*.cpp and guideaction.cpp call. Each member's default is the client's
/// answer when the object it asks is not there (no player, no dialog, no house), so a world that overrides nothing lets
/// no condition but the time and trigger ones pass. The game overrides what it has; the tests override what they test.
/// </summary>
public class GuideWorld
{
    // ---- time, scene and input ---------------------------------------------------------------------------------

    /// <summary>GetTickCountMs2: the client's millisecond clock.</summary>
    public virtual uint Now => (uint)Environment.TickCount;
    /// <summary>GetServerTime: the server's time in Unix seconds.</summary>
    public virtual long ServerTime => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>GFxSceneService::GetSceneId.</summary>
    public virtual int SceneId => 0;
    /// <summary>GFxSceneService::GetSubSceneId.</summary>
    public virtual int SubSceneId => 0;
    /// <summary>FindCutSceneCinematic(0x4e52): the cut scene cinematic pane's model; null while there is none (the client's
    /// SequenceCamera then still changes the sub scene but starts no cinematic and listens for no skip).</summary>
    public virtual Ms2.Ui.Hud.CutSceneCinematic Cinematic => null;
    /// <summary>GetStringCommon(id): the common string table's text (the skip prompt's key cap and label).</summary>
    public virtual string CommonString(int id) => "";
    /// <summary>GFxSceneService::SetSubScene (SequenceCamera's cinematic scene and back, guideaction.cpp:1162 and :1195): the
    /// cinematic sub scene 0x6200041 is the cut scene pane's, and any other id leaves it (<see cref="Ms2.Ui.Hud.CutSceneCinematic.SetSubScene"/>).</summary>
    public virtual void SetSubScene(int id) => Cinematic?.SetSubScene(id);
    /// <summary>CUIService::IsTextFieldFocused (<see cref="InputBlock.TextFieldFocused"/>).</summary>
    public virtual bool TextFocused => InputBlock.TextFieldFocused();
    /// <summary>The keyboard's IsKeyDown(key, false, 0).</summary>
    public virtual bool IsKeyDown(int key) => false;
    /// <summary>CInputKeyHandler::IsActionKeyDown(action, false, 0).</summary>
    public virtual bool IsActionKeyDown(int action) => false;
    /// <summary>CKeyTable::FindKeyByActionAndPriority: the key of an action's binding of a priority (0 when none).</summary>
    public virtual int FindKeyByActionAndPriority(int action, int priority) => 0;
    /// <summary>CKeyTable::GetPairKey: the other key of a paired binding.</summary>
    public virtual bool GetPairKey(int key, out int pair) { pair = 0; return false; }
    /// <summary>The input device state UITextBase::ControllerMatches reads: 0 the keyboard, 1 a gamepad.</summary>
    public virtual int GamepadState => 0;
    /// <summary>CKeyTable::GetActionKeyName: the key name of an action's binding of a priority ("" when none).</summary>
    public virtual string ActionKeyName(int action, int priority) => "";
    /// <summary>CGameOption's guide mode (m_nMode of FUN_140e09150): 0 shows only the forced guide events.</summary>
    public virtual int GuideMode => 1;
    /// <summary>The guide mode a game option block gives: the byte at +2 of the interface block (CGameOptionInterface's
    /// "show tip text" switch, EnableShowTipText, gameoptionstruct.cpp:1221, default on), which UpdateEntities hands
    /// ProcessEntity (guideentity_1b.cpp:383, :628). Switched off, only the forced events run.</summary>
    public static int ModeOf(Ms2.Formats.Options.GameOption.Interface option) => option is { EnableShowTipText: false } ? 0 : 1;
    /// <summary>DAT_143ab2890: a field move is in progress (FieldId fails meanwhile).</summary>
    public virtual bool Migrating => false;
    /// <summary>The cut scene movie dialog (0x4e7e) plays: no guide update and no trigger meanwhile.</summary>
    public virtual bool CutScenePlaying => false;

    /// <summary>The guide event pane (FindGuideEvent(0x4e53)); null while it is not there.</summary>
    public virtual IGuideEventPane Pane => null;
    /// <summary>The app has an active window (GetState()->m_pActiveWnd): the load errors are shown then.</summary>
    public virtual bool AppActive => true;
    /// <summary>FUN_1412751b0(text, 0x14): the manager's messages (load errors, debug lines). STILL-OPEN: which notice
    /// kind 0x14 shows as; the default drops them.</summary>
    public virtual void GuideLog(string text) { }

    // ---- dialogs -------------------------------------------------------------------------------------------------

    /// <summary>FindDialog(id).</summary>
    public virtual GuideDialog FindDialog(int id) => null;
    /// <summary>Unk_GaGetUIByName&lt;UIDialog&gt;(name).</summary>
    public virtual GuideDialog FindDialog(string name) => null;
    /// <summary>OpenDialog(id) (the OpenDialog action).</summary>
    public virtual void OpenDialog(int id) { }

    /// <summary>The achieve dialog (0x4e73) is open and not hidden: its tab; else null.</summary>
    public virtual int? AchieveTab => null;
    /// <summary>The inventory (0x4e2d) is open: its selected tab; else null.</summary>
    public virtual int? InventoryTab => null;
    /// <summary>The party dialog: IsObserveModeAvailable; null when there is none.</summary>
    public virtual bool? CanObserveMode => null;
    /// <summary>The chat emoticon dialog (0x4f80): whether m_setNewGroups (+0x178, UIChatEmoticonDialog) is non-empty
    /// (CGuideConditionChatEmoticon::vfunc_3, unit_1413a9df0_2.cpp:993-996); null when there is none.</summary>
    public virtual bool? ChatEmoticonFlag => null;
    /// <summary>The mastery dialog (0x4f1e): its main / sub tab index; null when there is none.</summary>
    public virtual int? MasteryMainTab => null;
    public virtual int? MasterySubTab => null;
    /// <summary>The mentoring dialog (0x4f4b) is open and shows a page of this name.</summary>
    public virtual bool MentoringPageShown(string page) => false;
    /// <summary>The game menu (0x4e28): IsMenuExpanded(name); null when there is none.</summary>
    public virtual bool? MenuExpanded(string name) => null;
    /// <summary>The instrument dialog (0x4eec): HasAnyScore / the tab; null when there is none.</summary>
    public virtual bool? InstrumentHasScore => null;
    public virtual int? InstrumentTab => null;
    /// <summary>The enchant dialog (0x4e92): an item is selected; null when there is none.</summary>
    public virtual bool? EnchantHasItem => null;
    /// <summary>The UGC management dialog (0x4ec5) is there and not hidden.</summary>
    public virtual bool UgcManagementShown => false;
    /// <summary>CubeHolderManager::GetSelectedItemId (@0x1410b5bc0, cubemapinformationservice_2.cpp:169-172): the selected
    /// cube's item id, 0 when none is selected. The manager lives for the whole session, so there is always an answer.</summary>
    public virtual int CubePaletteSelection => 0;

    // ---- the player ----------------------------------------------------------------------------------------------

    /// <summary>WorldService::GetLocalPlayer is set.</summary>
    public virtual bool HasPlayer => false;
    /// <summary>The player's position (vfunc_18).</summary>
    public virtual Vector3 PlayerPosition => Vector3.Zero;
    /// <summary>The cell of the active cube craft when the player has a construction guide; else null.</summary>
    public virtual Vector3? ConstructionCell => null;
    public virtual bool InBattle => false;
    /// <summary>IsCubeMode1 (ConstructMode) and MyPC FUN_141527f60 (Constructable).</summary>
    public virtual bool CubeMode => false;
    public virtual bool Constructable => false;
    public virtual bool Dead => false;
    /// <summary>FindQuickSlotBySkill: the quick slot holding a skill, -1 when none.</summary>
    public virtual int FindQuickSlotBySkill(int skillId) => -1;
    /// <summary>The skill id in a quick slot.</summary>
    public virtual int QuickSlotSkill(int slot) => 0;
    /// <summary>The stat manager's remaining points; null when there is no stat manager.</summary>
    public virtual int? StatPointsLeft => null;
    public virtual int JobGroup => 0;
    public virtual int SubJob => 0;
    public virtual int Level => 0;
    /// <summary>The player's state id (State; PlayingInstrument tests 0x2f).</summary>
    public virtual int PlayerState => 0;
    /// <summary>FUN_14166cc80 while playing an instrument (PlayingInstrument tests 0x7f; STILL-OPEN what it is).</summary>
    public virtual int InstrumentMotion => 0;
    public virtual bool PetSummoned => false;
    public virtual int TitleCount => 0;

    // ---- items ---------------------------------------------------------------------------------------------------

    /// <summary>CountItemsOfType(type) over the inventory.</summary>
    public virtual int CountItemsOfType(int itemType) => 0;
    /// <summary>FUN_1413a9ac0: the indoor install items (CountInDoorInstallItem).</summary>
    public virtual int CountIndoorInstallItems => 0;
    /// <summary>An inventory item that is valid, has a cube texture mesh and no UGC id, of a type (0 any).</summary>
    public virtual bool HasDesignItem(int itemType) => false;
    /// <summary>The equipment slot at (slot name, slot type): null when there is none; else its item id and whether an
    /// item is in it and valid.</summary>
    public virtual GuideEquipSlot? Equip(string slotName, int slotType) => null;
    public virtual bool HasItemCount(int itemId, int count) => false;
    public virtual bool HasItemOfType(int itemType) => false;
    public virtual bool HasItemWithIconCode(int iconCode) => false;
    /// <summary>GetIconCode(item id) (the AddItemByIconType trigger).</summary>
    public virtual int IconCodeOf(int itemId) => 0;

    // ---- the field -----------------------------------------------------------------------------------------------

    public virtual int FieldId => 0;
    /// <summary>The field's continent code; null when there is no field data.</summary>
    public virtual int? ContinentCode => null;
    /// <summary>DungeonEnterState(dungeon id).</summary>
    public virtual int DungeonEnterState(int dungeonId) => -1;
    /// <summary>The nearest interactable object (FUN_141bc6090(pos, 1)): null when none; else whether its five gates
    /// pass (vfunc_7, FUN_1413fdfc0, CheckItemRequirement, HasAnyRequiredItem, HasRequiredMastery).</summary>
    public virtual bool? NearestInteractableUsable => null;
    /// <summary>The interact object of an id near the player: null when none; else its distance and state.</summary>
    public virtual (float Distance, int State)? InteractObject(int interactId) => null;
    /// <summary>The portal list near the player is not empty.</summary>
    public virtual bool PortalNearby => false;
    /// <summary>FUN_141bc2f40 (ReturnPortal).</summary>
    public virtual bool ReturnPortal => false;

    // ---- quests, achievements, guild -----------------------------------------------------------------------------

    public virtual bool IsQuestRewarded(int questId) => false;
    public virtual bool IsQuestActive(int questId) => false;
    public virtual bool IsQuestComplete(int questId) => false;
    /// <summary>HasCompletedOfType(achieve type) (AchieveExistTrophy).</summary>
    public virtual bool HasTrophyOfType(int? type) => false;
    public virtual bool InGuild => false;
    /// <summary>FUN_1404c6160: a guild PvP season runs.</summary>
    public virtual bool GuildPvpSeason => false;
    /// <summary>The HasManufacture condition's answer.</summary>
    public virtual bool HasManufacture => false;

    // ---- money, home and UGC -------------------------------------------------------------------------------------

    /// <summary>The balance of a HasMoney type: 0 meso, 1 merat, then the globals DAT_143ab28b8, b0, c0, c8, d0, d8, e0
    /// (2 karma, 3 honor, 4 lu by the loader's names; 5-8 STILL-OPEN).</summary>
    public virtual long Balance(int moneyType) => 0;
    /// <summary>The house mode (HomeMode) and FUN_1410d5640 (IsMyHome).</summary>
    public virtual int HouseMode => 0;
    public virtual bool IsMyHome => false;
    public virtual bool HasCubeOfItem(int itemId) => false;
    public virtual int CubeCount => 0;
    public virtual bool HasCubeWithIconCode(int iconCode) => false;
    /// <summary>The cube at a point: null when none; else whether its item is attachable (the item data's m_nValue).</summary>
    public virtual bool? CubeAttachableAt(Vector3 pos) => null;
    /// <summary>The UGC map info's expiry (Unix seconds); null without a player or UGC map info.</summary>
    public virtual long? UgcMapExpire => null;
    /// <summary>FUN_140d56470 &gt; 0 (UgcCollectMoney).</summary>
    public virtual bool UgcMoneyToCollect => false;
    /// <summary>The merat market's earliest sale end (Unix seconds, 0 none); null without the market.</summary>
    public virtual long? EarliestSaleEnd => null;

    // ---- what the actions do -------------------------------------------------------------------------------------

    /// <summary>The minimap (0x4e29): SetMax and OnTabKeyDown / OnTabKeyUp.</summary>
    public virtual void SetMinimapMaximized(bool on) { }
    /// <summary>The field's effect service (CEffectService); null while there is none, and no effect plays.</summary>
    public virtual Ms2.Formats.World.IRegionSkillEffects Effects => null;
    /// <summary>CEffectService FUN_1411a49c0 (guideaction.cpp:447) of a target with no object, the path and the transform
    /// (translate, rotation NiMatrix3::FromEulerAnglesXYZ of <paramref name="eulerRadians"/>, scale): a kept effect's handle
    /// (0 none).</summary>
    public virtual int PlayEffect(string path, Vector3 translate, Vector3 eulerRadians, float scale) =>
        Effects?.Spawn(path, new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(translate.X, translate.Y, translate.Z),
            Ms2.Formats.World.RegionSkillObject.EulerXyzRadians(eulerRadians.X, eulerRadians.Y, eulerRadians.Z), scale), false, 0) ?? 0;
    /// <summary>CEffectService FUN_1411a6060 (guideaction.cpp:457, effectservice.cpp:1446-1459): the kept effect ends at once.</summary>
    public virtual void StopEffect(int handle) => Effects?.FadeOut(handle, 0);
    /// <summary>EquipWeaponTutorial (guideaction.cpp:1078-1090): UIInventoryDialog::SetAlignMode(isUse) and the my-info
    /// dialog's SetUseOpenAnim(isUse) on start, both 0 on stop. The base keeps no inventory.</summary>
    public virtual void SetInventoryTutorial(int mode) { }
    /// <summary>SetUseOpenAnim (@0x141a5d0a0, uimyinfodialog.cpp:153-157): the my-info dialog's s_nUseOpenAnim, set by the same
    /// EquipWeaponTutorial start / stop as <see cref="SetInventoryTutorial"/>.</summary>
    public virtual void SetUseOpenAnim(int n) { }
    /// <summary>The camera mode (SequenceCamera skips the interpolation in mode 2).</summary>
    public virtual int CameraMode => 0;
    public virtual void CameraInterpolation(float time) { }
    /// <summary>Queues trigger camera steps.</summary>
    public virtual void QueueCameraSteps(IReadOnlyList<int> cameraIds) { }
    /// <summary>CGuideActionOpenDialog::vfunc_3's name branch (@0x141383070, guideaction.cpp:385-390): the dialog of the name
    /// (Unk_GaGetUIByName, a singleton the client always holds) opens unless it is open (FUN_141924630, then FUN_141924680).
    /// A host that builds its dialogs when first opened has no object for a closed one, so the lookup answers null and the
    /// host's <see cref="OpenClosedDialog"/> opens it by name (the lookup's closed stand-in, <see cref="GuideClosedDialog"/>, has
    /// no movie to open, so it takes that way too); an open one is left alone.</summary>
    public virtual void OpenDialog(string name)
    {
        var d = FindDialog(name);
        if (d is { IsOpen: true }) return;
        if (d == null || d is GuideClosedDialog) OpenClosedDialog(name);
        else d.Open();
    }
    /// <summary>Opens a dialog the lookup did not find (not built yet, so closed); the host does nothing for a name it does not know.</summary>
    protected virtual void OpenClosedDialog(string name) { }
    /// <summary>CGuideActionSequenceCamera::vfunc_3 (@0x141385770, guideaction.cpp:1163-1175), after its SetSubScene(0x6200041):
    /// the cinematic dialog (0x4e52) starts cinematic 3 with an empty text, shows the skip prompt in state 3 with the key cap
    /// (common 0x666) and the label (0x667), and NotifyCutSceneCinematicSkip runs <paramref name="onSkip"/>. False when the
    /// dialog is not there. With a gamepad (<see cref="GamepadState"/>) the key cap is the pad's cancel key, GetActionKeyName(0x49409, 2).</summary>
    public virtual bool StartCinematicSkip(Action onSkip)
    {
        if (Cinematic is not { } pane) return false;
        StopCinematicSkip();
        pane.StartCinematic(GuideCinematicId, "");
        string key = GamepadState != 0 ? ActionKeyName(0x49409, 2) : CommonString(0x666);
        pane.SetSkip(GuideSkipState, key, CommonString(0x667));
        cinematicSkip = onSkip;
        pane.Skipped += cinematicSkip;
        return true;
    }
    /// <summary>vfunc_4's UnregisterNotify (guideaction.cpp:1198): the skip is no longer heard.</summary>
    public virtual void StopCinematicSkip()
    {
        if (cinematicSkip != null && Cinematic is { } pane) pane.Skipped -= cinematicSkip;
        cinematicSkip = null;
    }
    /// <summary>The cinematic id (StartCinematic(3, "")) and the skip prompt's state (FUN_141907d60(3, ...)) of a guide camera sequence.</summary>
    public const int GuideCinematicId = 3, GuideSkipState = 3;
    Action cinematicSkip;
    /// <summary>The smart recommend dialog (0x4e9e): set the item code and reopen it.</summary>
    public virtual void SmartRecommend(int code) { }
    /// <summary>The game menu (0x4e28) and the gamepad menu (0x4f63): SetMenuEnable(int nId, int nEnable), the action's raw
    /// enabled value as vfunc_3 hands it on.</summary>
    public virtual void SetMenuEnable(int menuId, int enable) { }
    /// <summary>The side NPC talk popup (0x4f57).</summary>
    public virtual void ShowSideNpcTalk(GuideSideTalk talk) { }
    /// <summary>Sends a packet.</summary>
    public virtual void Send(IOutPacket packet) { }
}

/// <summary>An equipment slot as EquipItem reads it.</summary>
public readonly record struct GuideEquipSlot(int ItemId, bool HasValidItem);

/// <summary>A dialog as the guide reads it (UIDialog).</summary>
public abstract class GuideDialog
{
    /// <summary>GetTypeName (UIObject's vfunc, the client's by-name registry compares it): the default is UIDialog's
    /// "Dialog". The game's wrapper gives its controller's own name.</summary>
    public virtual string TypeName => "Dialog";
    /// <summary>vfunc_55: hidden (not shown).</summary>
    public abstract bool Hidden { get; }
    /// <summary>FUN_141924630: open.</summary>
    public virtual bool IsOpen => !Hidden;
    /// <summary>vfunc_82 (uidialog.cpp:914): the dialog's sub index (-1 by default).</summary>
    public virtual int SubIndex => -1;
    /// <summary>FUN_141924680: opens it.</summary>
    public virtual void Open() { }
    /// <summary>GetDisplayObject: the movie's root; null when it has none.</summary>
    public virtual GuideNode Root => null;
    /// <summary>GetChild&lt;ASDisplayObject&gt;(name): a control of the movie by name.</summary>
    public virtual GuideNode Child(string name) => Root?.Child(name);
}

/// <summary>A display object of a dialog's movie (ASDisplayObject, ASButton).</summary>
public abstract class GuideNode
{
    public abstract bool Visible { get; }
    /// <summary>ASButton::IsSelected.</summary>
    public virtual bool Selected => false;
    /// <summary>ASDisplayObject's x, y and z.</summary>
    public abstract (double X, double Y, double Z) Position { get; }
    /// <summary>ASDisplayObject::GetWidthCeil (asdisplayobject.cpp:539).</summary>
    public virtual double WidthCeil => 0;
    /// <summary>Ours: how much larger the touch controls draw it and what is in it. 1 on a PC.</summary>
    public virtual double Scale => 1;
    /// <summary>The child of a name.</summary>
    public abstract GuideNode Child(string name);
}

/// <summary>The guide event pane (UIGuideEvent, 0x4e53) the UI actions drive.</summary>
public interface IGuideEventPane
{
    /// <summary>FUN_1422dc2d0: the movie is loaded (UpdateEntities waits for it).</summary>
    bool Loaded { get; }
    void ShowTutorial(int entityId, int textId, bool first);
    void HideTutorial(int entityId);
    bool TutorialShowing { get; }
    /// <summary>ShowSummary (guideId, stringId, durationMs): the action passes 0; the server's trigger packets pass
    /// theirs (triggerservice.cpp:994).</summary>
    void ShowSummary(int entityId, int textId, int durationMs = 0);
    void HideSummary(int entityId);
    bool SummaryShowing { get; }
    void AddArrow(GuideArrow arrow);
    void ReleaseArrow(int entityId);
    void QueueOrShowTextTip(int entityId, int textId);
    void AdvanceTextTip(int entityId);
    /// <summary>The entity id of the last closed text tip (LastClosedTextTip).</summary>
    int LastClosedTip { get; }
}

/// <summary>A guide arrow (UIArrow): where it points and the text beside it.</summary>
public record GuideArrow(int EntityId, Vector3 Offset, int Direction, int Align, int TextId);

/// <summary>An arrow at a dialog's control (UIArrowDialog). <see cref="PosKind"/> is customPosType's text
/// (SetKindFromName).</summary>
public record GuideDialogArrow(int EntityId, Vector3 Offset, int Direction, int Align, int TextId, int DialogId, string DialogName,
    int ChildIndex, IReadOnlyList<string> ChildPath, IReadOnlyList<string> FocusDialogs, string PosKind, int PosValue)
    : GuideArrow(EntityId, Offset, Direction, Align, TextId);

/// <summary>GetGameMenuPathPosition's moved-entry answer (uiguideeventarrow.cpp:919-928): the shown entry's place
/// and half width, or <see cref="Fail"/> when the movie's getChildObjectPos gave no object — the client's whole
/// lookup fails then (:920-921).</summary>
public readonly record struct GuideMenuMoved(bool Fail, double X, double Y, double HalfWidth);

/// <summary>The inventory as the item and tab arrows ask it (UIInventoryDialog): the selected tab's items in slot
/// order with what the kinds match on, and the movie's scroll page. The HUD builds it from its open inventory.</summary>
public sealed class GuideInventory
{
    /// <summary>GetItemsInCategory(GetSelectedTab) (inventory.cpp:986): the tab's items by slot; the arrow walks them
    /// for the first valid one its kind matches.</summary>
    public IReadOnlyList<GuideInventoryItem> Items;
    /// <summary>GetScrollPosition (uiinventorydialog.cpp:1125): the movie's slot list scroll — the first visible row.</summary>
    public int ScrollPage;
}

/// <summary>One item of the selected tab as IsItemMatchingKind (@0x14195f600) reads it: the item id, the data's type
/// and icon code, a cube texture mesh without a UGC id, and the item's validity (CItem FUN_140528980, item.cpp:1717
/// without its pet, maid and score exceptions).</summary>
public readonly record struct GuideInventoryItem(int Slot, int ItemId, int Type, int IconCode, bool CubeMesh, bool UgcId, bool Valid);

/// <summary>The side NPC talk popup's content (SideNpcTalk): kind 0 talk, 1 movie, 2 cutin, 3 talkbottom.</summary>
public record GuideSideTalk(int Kind, string Usm, IReadOnlyList<int> ScriptIds, string Illust, long Duration, string Voice, string Sound);
