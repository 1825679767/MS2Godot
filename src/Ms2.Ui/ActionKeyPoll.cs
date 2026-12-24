namespace Ms2.Ui;

/// <summary>The live field actions the action key can run, in the client's key order (Unk_ActionKeyManager's CRBMap).</summary>
public enum ActionKeyTarget
{
    /// <summary>m_nCur 0x1e: no action applies.</summary>
    None,
    /// <summary>FunctionCubeAction (1, actionkeyobject.cpp:515, :2020-2120): the nearest usable function cube in reach.</summary>
    FunctionCube,
    /// <summary>HomemadeCubeAction (2, actionkeyobject.cpp:523, :2600-2683): nearby usable breeding (7) or farming (8) cubes.</summary>
    HomemadeCube,
    /// <summary>GatheringAction (4), TaxiStationAction (8), InteractNpcAction (0x11) and InteractAction (0x12).</summary>
    Interact,
    /// <summary>PortalAction (0x13).</summary>
    Portal,
    /// <summary>TalkAction (0x14, actionkeyobject.cpp:511).</summary>
    Talk,
    /// <summary>LiftCubeAction (0x15, actionkeyobject.cpp:510, vfunc_5 @0x140957720).</summary>
    Lift,
    /// <summary>BillBoardInteractAction (0x18).</summary>
    BillBoard,
    /// <summary>BannerAction (0x19, actionkeyobject.cpp:2757-2857), in the normal map only: join another player's RPS or Couple Dance banner.</summary>
    Banner,
    /// <summary>PutDownLiftableAction (0xc), in the cube-mode map only (actionkeyobject.cpp:534).</summary>
    PutDownLiftable,
    /// <summary>ReactorAction (0x1a, actionkeyobject.cpp:2860-2990), in the normal map only.</summary>
    Reactor,
    /// <summary>HoldPCAction (0x1b, actionkeyobject.cpp:2298-2380), in the normal map only: board another player's mount.</summary>
    HoldPc,
    /// <summary>HoldAction (6, actionkeyobject.cpp:2196-2295), in the normal map only: hold on to an npc with hold nodes, or
    /// let go. Polled inside the interact part, after gathering (4) and before quest user find (7).</summary>
    Hold,
    /// <summary>QuestUserFindAction (7, actionkeyobject.cpp:3006-3063), in the normal map only: interact with a nearby player
    /// matching an active user_find (0x11f) quest condition. Polled inside the interact part, after hold (6) and before taxi (8).</summary>
    QuestUserFind,
    /// <summary>PullObjectWeaponAction (0xd, actionkeyobject.cpp:1809-1968), in the normal map only: pull the object weapon cube
    /// in front off its cell. Polled inside the interact part, after the taxi (8) and before the interact npc (0x11).</summary>
    PullWeapon,
    /// <summary>RegistUgcAction (0x10, actionkeyobject.cpp:1736-1807), in the normal map only: interact with a nearby visible
    /// UGC banner entity (MS2UccProp, model 0xc7f9dd65) to open UIUGCBannerDialog (0x4e70) or UIUGCImageUploadDialog (0x4e56).</summary>
    RegistUgc,
    /// <summary>TreeWateringAction (0x1c, actionkeyobject.cpp:3118-3212), in the normal map only: water the event's tree.</summary>
    TreeWatering,
    /// <summary>FishingAction (5, actionkeyobject.cpp:827-838), the only action of the fishing map (m_actionsFishing) the poll uses
    /// while the pc is fishing (GetActiveActionMap @0x140953770): it sends Fishing mode 9 with the float's cell.</summary>
    Fishing,
    /// <summary>FittingDollAction (0xe, actionkeyobject.cpp:2124-2193), in the normal map only: opens UIFittingDollDialog (0x4e77).</summary>
    FittingDoll,
    /// <summary>NurturingCubeAction (3, actionkeyobject.cpp:2685-2755): feed, play with, or claim gift from a nearby nurturing nest.</summary>
    Nurturing,
    /// <summary>ReleasePCAction (0, actionkeyobject.cpp:2383-2456), the first key of the normal map: let go of another player's
    /// mount seat.</summary>
    ReleasePc,
    /// <summary>PickUpAction (0x1d), the global client's last key of the normal map: the nearest drop's name as the prompt; the key
    /// itself does nothing here (the get key's own poll takes the drop).</summary>
    PickUp,
}

/// <summary>
/// Unk_ActionKeyManager::Update (@0x140952ef0, actionkeyobject.cpp:549-603) and ActivateCurrentAction (@0x140953310,
/// :608-624): the actions are polled at most every 100 ms, by ascending key, and the first whose vfunc_1 applies is the
/// current one; the key runs only that action, so a refused action never hands the key to a later one.
/// </summary>
public struct ActionKeyPoll
{
    /// <summary>The poll interval (nNow - m_nNextTick &lt; 100 returns, :552).</summary>
    public const uint IntervalMs = 100;

    uint nextTick;
    bool started;

    /// <summary>The current action (m_nCur).</summary>
    public ActionKeyTarget Current;

    /// <summary>True when a poll is due at <paramref name="nowMs"/> (unsigned, so it survives the tick counter's wrap);
    /// the poll's time is then kept.</summary>
    public bool Due(uint nowMs)
    {
        if (started && nowMs - nextTick < IntervalMs) return false;
        started = true;
        nextTick = nowMs;
        return true;
    }

    /// <summary>The first action that applies, by key: release pc (0), function cube (1), homemade cube (2), nurturing (3), interact (4 / 0x11 / 0x12),
    /// fitting doll (0xe), portal (0x13), talk (0x14), lift (0x15), billboard (0x18), banner (0x19), reactor (0x1a), hold pc (0x1b),
    /// tree watering (0x1c), pick up (0x1d).</summary>
    public static ActionKeyTarget Pick(bool interact, bool portal, bool talk, bool lift, bool billBoard, bool reactor = false,
        bool holdPc = false, bool treeWatering = false, bool functionCube = false, bool fittingDoll = false, bool nurturing = false,
        bool homemadeCube = false, bool banner = false, bool releasePc = false, bool pickUp = false) =>
        releasePc ? ActionKeyTarget.ReleasePc
        : functionCube ? ActionKeyTarget.FunctionCube
        : homemadeCube ? ActionKeyTarget.HomemadeCube
        : nurturing ? ActionKeyTarget.Nurturing
        : interact ? ActionKeyTarget.Interact
        : fittingDoll ? ActionKeyTarget.FittingDoll
        : portal ? ActionKeyTarget.Portal
        : talk ? ActionKeyTarget.Talk
        : lift ? ActionKeyTarget.Lift
        : billBoard ? ActionKeyTarget.BillBoard
        : banner ? ActionKeyTarget.Banner
        : reactor ? ActionKeyTarget.Reactor
        : holdPc ? ActionKeyTarget.HoldPc
        : treeWatering ? ActionKeyTarget.TreeWatering
        : pickUp ? ActionKeyTarget.PickUp
        : ActionKeyTarget.None;

    /// <summary>The fishing map (m_actionsFishing, :535): FishingAction (5) or nothing.</summary>
    public static ActionKeyTarget PickFishing(bool fishing) => fishing ? ActionKeyTarget.Fishing : ActionKeyTarget.None;

    /// <summary>
    /// Inserts RegistUgcAction (key 0x10, actionkeyobject.cpp:516) into a normal-map pick in the client's ascending key order:
    /// 0x10 runs after FunctionCube (1), Nurturing (3), Gathering (4), Hold (6), QuestUserFind (7), Taxi (8), PullWeapon (0xd),
    /// and FittingDoll (0xe), and ahead of InteractNpc (0x11), Interact (0x12), Portal (0x13), Talk (0x14), Lift (0x15),
    /// BillBoard (0x18), Reactor (0x1a), HoldPc (0x1b), and TreeWatering (0x1c).
    /// </summary>
    public static ActionKeyTarget ApplyRegistUgc(ActionKeyTarget picked, bool registUgc, int interactCode = 0) =>
        registUgc && RegistUgcReached(picked, interactCode) ? ActionKeyTarget.RegistUgc : picked;

    /// <summary>Whether Unk_ActionKeyManager::Update's walk (actionkeyobject.cpp:561-571) reaches RegistUgcAction (0x10): the
    /// first action whose vfunc_1 is true ends it, so 0x10's vfunc_1 (which picks the banner) is not called when an action
    /// of a lower key already won.</summary>
    public static bool RegistUgcReached(ActionKeyTarget picked, int interactCode = 0)
    {
        if (picked is ActionKeyTarget.FunctionCube or ActionKeyTarget.HomemadeCube or ActionKeyTarget.Nurturing) return false;
        if (picked == ActionKeyTarget.Interact && interactCode is > 0 and < 0x10) return false;
        return picked is ActionKeyTarget.Interact or ActionKeyTarget.Portal or ActionKeyTarget.Talk
            or ActionKeyTarget.Lift or ActionKeyTarget.BillBoard or ActionKeyTarget.Banner or ActionKeyTarget.Reactor
            or ActionKeyTarget.HoldPc or ActionKeyTarget.TreeWatering or ActionKeyTarget.PickUp or ActionKeyTarget.None;
    }

    /// <summary>The cube-mode map (m_actionsCubeMode, actionkeyobject.cpp:531-534), used while the local pc is in cube mode
    /// (GetActiveActionMap @0x140953770, :707-717): put down liftable (0xc), portal (0x13), talk (0x14). Its BuyCubeAction
    /// (0x16) never applies (vfunc_1 @0x140956f50 returns 0, :1224).</summary>
    public static ActionKeyTarget PickCubeMode(bool putDown, bool portal, bool talk) =>
        putDown ? ActionKeyTarget.PutDownLiftable
        : portal ? ActionKeyTarget.Portal
        : talk ? ActionKeyTarget.Talk
        : ActionKeyTarget.None;

    /// <summary>
    /// Update's change of m_nCur (:575-588): a polled action other than the current one becomes current only when its vfunc_4
    /// accepts. Only PortalAction overrides vfunc_4 (@0x1409559d0, :950-964; ActionKeyObject's returns 1, :735): it refuses
    /// without a picked portal (the one used last) and for a kind 1 portal, which it enters at once. A refused action leaves
    /// m_nCur as it was, so it is asked again at the next poll. True when m_nCur changed.
    /// </summary>
    public bool Offer(ActionKeyTarget polled, System.Func<bool> acceptPortal)
    {
        if (polled == Current) return false;
        if (polled == ActionKeyTarget.Portal && acceptPortal != null && !acceptPortal()) return false;
        Current = polled;
        return true;
    }

    /// <summary>
    /// The change of the current action as Unk_ActionKeyManager::Update (@0x140952ef0, actionkeyobject.cpp:572-586) does it: the
    /// current action's vfunc_3 runs first (<paramref name="leaveOld"/>, given the current and the polled target), and only then
    /// the polled action's vfunc_4 may refuse (<see cref="Offer"/>). The old action's vfunc_3 runs whether or not the new one
    /// accepts, so a refused portal still ends the interact pick of the display image the player just left. The target is
    /// not the client's key (the interact target stands for several keys), so the handler is called at every poll and tells the
    /// keys apart itself. True when the current action changed.
    /// </summary>
    public bool Update(ActionKeyTarget polled, System.Func<bool> acceptPortal, System.Action<ActionKeyTarget, ActionKeyTarget> leaveOld)
    {
        leaveOld?.Invoke(Current, polled);
        return Offer(polled, acceptPortal);
    }

    /// <summary>ActivateCurrentAction (:612-614): the current action runs only if the active map has its key, so an action
    /// picked before the cube mode changed (until the next poll) does nothing. Portal and talk are in both maps; put down
    /// liftable only in the cube-mode one.</summary>
    public readonly bool InActiveMap(bool cubeMode, bool fishingMap = false) =>
        fishingMap && !cubeMode
            ? Current is ActionKeyTarget.None or ActionKeyTarget.Fishing
            : Current == ActionKeyTarget.Fishing ? false
            : cubeMode
            ? Current is ActionKeyTarget.None or ActionKeyTarget.PutDownLiftable or ActionKeyTarget.Portal or ActionKeyTarget.Talk
            : Current != ActionKeyTarget.PutDownLiftable;

    /// <summary>ActivateCurrentAction: the action the key runs, none while an item is held (:620,
    /// MyPC::GetHeldItem).</summary>
    public readonly ActionKeyTarget OnPress(bool heldItem) => heldItem ? ActionKeyTarget.None : Current;

    /// <summary>
    /// ActionKeyObject::vfunc_11 (@0x140954140, actionkeyobject.cpp:756, false) and its sole override
    /// InteractNpcAction::vfunc_11 (@0x140967a50, :1709, true; registered at key 0x11 in Unk_ActionKeyManager::m_actions, :513):
    /// whether holding the action key (0x493e2) runs the action via TryActivateCurrentAction (@0x140953410, :628-645).
    /// Every other registered action returns false and runs only on the rising edge via ActivateCurrentAction.
    /// </summary>
    public static bool HoldEnabled(int actionCode) => actionCode == 0x11;

    /// <summary>
    /// UISceneGame::vfunc_13 (@0x141aca870, uiscenegame.cpp:1429-1436) with TryActivateCurrentAction (@0x140953410,
    /// actionkeyobject.cpp:628-645) and ActivateCurrentAction (@0x140953310, :608-624): while the action key is down,
    /// a hold-enabled action (<see cref="HoldEnabled"/>, InteractNpcAction 0x11) in the active map activates on every
    /// tick (without the held-item gate, as StateInteractionNpc::vfunc_4 drops a held item); every other action activates
    /// only on a fresh press (<paramref name="pressed"/>) when no item is held.
    /// </summary>
    public readonly ActionKeyTarget OnKey(bool down, bool pressed, int actionCode, bool heldItem, bool cubeMode, bool fishingMap = false)
    {
        if (!down || Current == ActionKeyTarget.None || !InActiveMap(cubeMode, fishingMap))
            return ActionKeyTarget.None;
        if (HoldEnabled(actionCode))
            return Current;
        return pressed ? OnPress(heldItem) : ActionKeyTarget.None;
    }
}

/// <summary>
/// Per-tick edge and latch gate for the field interact action key (0x493e2). Tracks physical key/pad down state
/// independently from <see cref="InputBlock.ActionKeys"/> and <see cref="FieldMoveCover.Up"/> so:
/// 1) confirming or hitting a message box with Interact (Space / pad button) never leaks into field actions or an open
///    NPC talk until the key is released (matching UISwfEntityManager::FUN_1422d1c20 layer-0 consumption);
/// 2) holding the key across a loading screen or field transition never synthesizes a false rising edge when the cover
///    drops or the new field initializes.
/// </summary>
public struct ActionKeyGate
{
    bool held;
    bool consumedByBox;

    /// <summary>Seeds held state when a field starts so an already-held key does not synthesize a press.</summary>
    public void Reset(bool rawDown)
    {
        held = rawDown;
        consumedByBox = false;
    }

    /// <summary>
    /// Advances one tick and returns whether the interact key may act (<c>Active</c>) and whether this tick is a
    /// fresh rising edge (<c>Pressed</c>). <paramref name="boxConsumed"/> is latched until <paramref name="rawDown"/>
    /// goes false, at which point it is cleared.
    /// </summary>
    public (bool Active, bool Pressed) Step(bool rawDown, bool actionKeysAllowed, bool boxShown, ref bool boxConsumed)
    {
        if (!rawDown)
        {
            consumedByBox = false;
            boxConsumed = false;
        }
        if (boxConsumed) consumedByBox = true;
        bool pressed = rawDown && !held;
        held = rawDown;
        bool active = actionKeysAllowed && rawDown && !consumedByBox && !boxShown;
        return (active, active && pressed);
    }
}
