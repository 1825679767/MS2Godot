namespace Ms2.Ui;

/// <summary>
/// CInputKeyHandler::FUN_14116d7a0 (@0x14116d7a0, inputkeyhandler.cpp:130) with the mask 0xf every caller passes: input is
/// held back. It reads no key: the bits are 1 = the loading screen's flag (SetModifier1, from UILoadingProgress::StartProgress,
/// uiloadingprogress.cpp:88, :117; ours <see cref="FieldMoveCover"/>), 2 = a text field has the focus
/// (CUIService::IsTextFieldFocused; ours <see cref="TextFieldFocused"/>), 4 = an ensemble is played
/// (CInstrumentManager::IsEnsemble) and 8 = the typing game is on (SetModifier2, uitypinggamedialog.cpp:296).
/// Callers: the action keys' gate (CKeyTable::FUN_141431fc0, keytable.cpp:2620, for ExecuteActionKey and the quick slot
/// item keys), the own player's key reads (Unk_PCMove::FUN_141683ef0 @0x141683ef0: movement, jump, casts, pickup), the
/// quick slot icon tween (SkillSlot::FUN_14175f200, skillslot.cpp:902) and the chat window's key gate
/// (UIMessenger::FUN_141a12f30, uimessenger.cpp:1613).
/// </summary>
public static class InputBlock
{
    /// <summary>CUIService::IsTextFieldFocused; the game sets it, none by default.</summary>
    public static Func<bool> TextFieldFocused = () => false;

    /// <summary>CInstrumentManager::IsEnsemble (bit 4 of FUN_14116d7a0(0xf), inputkeyhandler.cpp:130-141); the game sets it.</summary>
    public static Func<bool> InstrumentEnsemble = () => false;

    /// <summary>The typing game holds the keyboard (SetModifier2, UITypingGameDialog::SetKeyModifier @0x140ee5fc0); the game sets it.</summary>
    public static bool TypingGame;

    /// <summary>The game connection is lost and being taken up again (<c>TcpTransport.Resuming</c>); the
    /// game sets it. It is read from the transport, so it ends with the resume, the give-up or the session. Not the client's: a
    /// request made meanwhile has no connection to go to and is dropped, so no key or click may start one. False on a server
    /// without the session resume extension.</summary>
    public static Func<bool> ConnectionHeld = () => false;

    /// <summary>The scene on screen is already left and only stays up until the next one can be built (a chosen language's tables are
    /// written first); the game sets it. Not the client's, whose scene change shows at once: a click on the old scene would act on
    /// a state it no longer belongs to (a second login, a character of the list just left). Boxes over the scene stay live.</summary>
    public static Func<bool> SceneLeaving = () => false;

    /// <summary>The scene on screen may start nothing: its connection is being taken up again (<see cref="ConnectionHeld"/>) or it is
    /// already left (<see cref="SceneLeaving"/>). For the gates that do not ask the loading screen's flag.</summary>
    public static bool RequestsHeld => ConnectionHeld() || SceneLeaving();

    /// <summary>No key or click reaches the field and its windows: a field move's loading screen is up
    /// (<see cref="FieldMoveCover.Up"/>), the connection is being taken up again (<see cref="ConnectionHeld"/>) or the scene is
    /// being left (<see cref="SceneLeaving"/>).</summary>
    public static bool SceneHeld => FieldMoveCover.Up || RequestsHeld;

    /// <summary>FUN_14116d7a0(0xf): the loading screen is up, a text field has the focus, instrument keyboard play is active, or the typing game is on.</summary>
    public static bool Active => SceneHeld || TextFieldFocused() || InstrumentEnsemble() || TypingGame;

    /// <summary>FUN_14116d7a0(0xb) (CameraMgr::FUN_140aea7f0, camera.cpp:1912; inputkeyhandler.cpp:130): loading screen (1),
    /// text field focus (2), or typing game (8); omits instrument ensemble (4).</summary>
    public static bool ToolCameraBlocked => SceneHeld || TextFieldFocused() || TypingGame;

    /// <summary>CUIService::FUN_141adbd10's flag (@0x141adbd10, uiservice.cpp:1163): GetMouseDelta gives the wheel as 0, so a
    /// notch does nothing in the field. A window's skill channel sets it (<see cref="KeyInput.WheelHeld"/>), and the build
    /// palette in its mode 1 (<paramref name="palette"/>, null without a session). The mouse over a window is the caller's.</summary>
    public static bool WheelHeld(UgcKeyController palette) => KeyInput.WheelHeld || palette?.WheelHeld == true;

    /// <summary>The whole of CUIService::FUN_141adbd10: the mouse is over a window (<paramref name="overUi"/>), or a window or
    /// the palette holds the wheel (<see cref="WheelHeld"/>, m_n124).</summary>
    public static bool MouseHeld(bool overUi, UgcKeyController palette) => overUi || WheelHeld(palette);

    /// <summary>The own pc's PCBase m_unk_158 (AddStateFlags), 0 without a pc; the game sets it.</summary>
    public static Func<uint> OwnStateFlags = () => 0;

    /// <summary>The own pc's AdditionalCliList stun (FUN_1409709b0, m_motion.m_nStun:
    /// <see cref="Skills.AdditionalBuffList.IsStunned"/>), false without a pc; the game sets it.</summary>
    public static Func<bool> OwnStunned = () => false;

    /// <summary>The own mount's AdditionalCliList stun: the Ridee is a PCBase with its own list (OnBuff finds it by its object
    /// id, FUN_141bd1200, scenestategame.cpp:7591-7603) and its own AdditionalCliList::Update latch (FUN_1409713b0,
    /// additionalcli_2.cpp:786-835, alive by the rider's stats the ride on copied, pcbase.cpp:3317-3320); false without a
    /// mount. The game sets it.</summary>
    public static Func<bool> RideeStunned = () => false;

    /// <summary>The own construction guide's AdditionalCliList stun, the same way (the guide is a PCBase registered by its
    /// object id, OnGuideObject scenestategame.cpp:12317, with its owner's stats, cubecraft_1.cpp:368-373); false without a
    /// guide. The game sets it.</summary>
    public static Func<bool> GuideStunned = () => false;

    /// <summary>Whether the own pc rides (PCBase m_spB10 set, pcbase.cpp:3314): its move keys and click move are then the
    /// mount's Unk_PCMove's (<see cref="RideeKeysBlocked"/>); false without a pc. The game sets it.</summary>
    public static Func<bool> OwnRiding = () => false;

    /// <summary>PCBase::IsDead of the local pc (WorldService::GetLocalPlayer), false without a pc; the game sets it. Unk_PCMove::
    /// FUN_141683ef0 asks it first for every owner (unit_141682f80.cpp:504), the own construction guide's and mount's too.</summary>
    public static Func<bool> OwnDead = () => false;

    /// <summary>PC::FUN_1416596d0 (@0x1416596d0, pc.cpp:1862) of the own pc: cube mode 1 (m_nCubeModeFFC == 1, building), false
    /// without a pc; the game sets it. FUN_141683ef0 asks it only when the owner is the local pc (unit_141682f80.cpp:513-514).</summary>
    public static Func<bool> OwnCubeMode1 = () => false;

    /// <summary>True while client-only Photo Mode is active; the game wires this to the active field Photo Mode state.</summary>
    public static Func<bool> PhotoMode = () => false;

    /// <summary>True while client-only Photo Mode blocks world/player/HUD input so nothing acts in the world or sends packets.</summary>
    public static bool PhotoModeActive => PhotoMode();

    /// <summary>CameraMgr::FUN_140aed3e0 (@0x140aed3e0, camera.cpp:1369-1374): the current camera mode's vfunc_34, true without
    /// a mode. Only the local camera mode overrides it (CLocalTargetCameraMode, localtargetcameramode.h:54: its setup's m_59,
    /// <see cref="LocalCameraSetup.CharacterMovable"/>); the game sets it.</summary>
    public static Func<bool> OwnCameraAllowsMove = () => true;

    /// <summary>
    /// What Unk_PCMove::FUN_141683ef0 (@0x141683ef0, unit_141682f80.cpp:495-518) asks before every own key read (move, jump,
    /// casts, pickup, the attack key), in its order: the local pc is dead (:504, <see cref="OwnDead"/>), input held
    /// (<see cref="Active"/>), PCBase::vfunc_63 is 0, a state flag held (the move channel of s_keyInput, flag 0x20,
    /// <see cref="KeyInputLayers"/>; the auto find camera, 0x100), or, with m_ready 0, the pc's buffs stun it (:509-511,
    /// <see cref="OwnStunned"/>), or the own pc is in cube mode 1 (:513-514, <see cref="OwnCubeMode1"/>: the construction
    /// guide reads the keys instead, <see cref="GuideKeysBlocked"/>), or the camera mode refuses (:515,
    /// <see cref="OwnCameraAllowsMove"/>: a local camera whose setup has CharacterMovable off). The cast keys are read through
    /// it (Unk_PCMove::WasKeyPressed @0x1416830b0 and IsKeyDown @0x141682f80 -> FUN_141684170 -> FUN_1416840c0 ->
    /// FUN_141683ef0, from MyPC::FUN_141526730 mypc.cpp:1767-1808), so a stunned, dead or building pc's keys cast nothing.
    /// </summary>
    public static bool OwnKeysBlocked => OwnDead() || Active || PhotoModeActive || OwnStateFlags() != 0 || OwnStunned()
        || OwnCubeMode1() || !OwnCameraAllowsMove();

    /// <summary>
    /// The same gate for the own construction guide's Unk_PCMove (CConstructionGuideObject, kind 0x6200081, whose move buffer
    /// StateFloat reads, statefloat.cpp:74-145): FUN_141683ef0 asks its owner, the guide, so the local pc's dead test
    /// (unit_141682f80.cpp:504), the held input and the camera (:515) are its terms, and the cube mode 1 test (:513, only for
    /// the local pc) is not: in cube mode 1 the keys move the guide, not the pc.
    /// The guide's own vfunc_63 (:507) reads the guide's flag word, which nothing sets: AddStateFlags passes changes on only to
    /// the ridee (pcbase.cpp:1228-1244) and the guide's set up (CGuideObject::vfunc_124, cubecraft_1.cpp:360-377) copies the
    /// owner's stats, not its flags; so it always passes. With m_ready 0 the guide's own list's stun (:509-511,
    /// <see cref="GuideStunned"/>) shuts it.
    /// </summary>
    public static bool GuideKeysBlocked => OwnDead() || Active || PhotoModeActive || GuideStunned() || !OwnCameraAllowsMove();

    /// <summary>PCBase::vfunc_63 (@0x14166ce00, pcbase.cpp:1248) of the own pc: no state flag held (<see cref="MoveGate.CanAct"/>).
    /// The own skill state's swing cancel asks it first (StateSkill::FUN_1417ed7f0, stateskill.cpp:1515).</summary>
    public static bool OwnCanAct => MoveGate.CanAct(OwnStateFlags());

    /// <summary>
    /// The terms of Unk_PCMove::FUN_141683ef0 a clicked quick slot's key meets: SkillSlot::vfunc_13 queues the slot's key
    /// (WorldService::FUN_141bc9fd0, worldservice_1.cpp:724), FUN_141bcd960 injects it as a press (:5736-5740), and MyPC reads
    /// it through WasKeyPressed like a typed key, so it casts nothing while the own pc holds a state flag (vfunc_63, the slot
    /// at 0x1f8, unit_141682f80.cpp:507: a message box's or a modal dialog's move layer 0x20, a cut scene, the world map's
    /// taxi mode, the auto find camera 0x100, a field's lock-my-pc), is stunned (:509-511, <see cref="OwnStunned"/>) or the
    /// camera mode refuses (:515, <see cref="OwnCameraAllowsMove"/>).
    /// It is read at the world tick the key is injected (<see cref="ClickedKeyQueue"/>), so FUN_14116d7a0(0xf)'s loading,
    /// ensemble and typing game terms are its terms too.
    /// The dead (:504, <see cref="OwnDead"/>) and cube mode 1 (:513-514, <see cref="OwnCubeMode1"/>) terms are its terms too.
    /// The text focus term (<see cref="TextFieldFocused"/>) is not asked: the click moved the client's one focus off a text
    /// field, but ours keeps a focus per movie, so the chat's focus is not cleared by a click on the quick slots. The click
    /// move's direction (Unk_PCMove::FUN_141683900, :428-430, through the same gate) asks it for the same reason.
    /// </summary>
    public static bool ClickedKeyBlocked => OwnDead() || SceneHeld || PhotoModeActive || InstrumentEnsemble() || TypingGame
        || !OwnCanAct || OwnStunned() || OwnCubeMode1() || !OwnCameraAllowsMove();

    /// <summary>The click move's gate (Unk_PCMove::FUN_141683900, unit_141682f80.cpp:428-430): the own pc's
    /// (<see cref="ClickedKeyBlocked"/>), or while it rides the mount's Unk_PCMove's, whose owner is the ridee: its own stun
    /// (<see cref="RideeStunned"/>) instead of the rider's, and no cube mode 1 term (:513, only for the local pc).</summary>
    public static bool ClickedMoveBlocked => !OwnRiding() ? ClickedKeyBlocked
        : OwnDead() || SceneHeld || PhotoModeActive || InstrumentEnsemble() || TypingGame || !OwnCanAct || RideeStunned()
          || !OwnCameraAllowsMove();

    /// <summary>
    /// The same gate for the own mount's Unk_PCMove (Ridee m_unk_6d8, whose IsActionKeyDown(0x49401) Ridee::UpdateRunEffects
    /// reads, ridee.cpp:719): FUN_141683ef0 asks its owner, the ridee, so the rider's stun is not its term.
    /// Its camera term (CameraMgr::FUN_140aed3e0, unit_141682f80.cpp:515) is asked for every owner, the own mount too: a
    /// running local camera without CharacterMovable shuts the mount's keys (<see cref="OwnCameraAllowsMove"/>).
    /// The local pc's dead test (:504, <see cref="OwnDead"/>) is asked for every owner, the mount too. The ridee's vfunc_63 (:507)
    /// is the rider's: the ride on copies the rider's flags into the ridee (PCBase m_unk_158, pcbase.cpp:3310) and
    /// PCBase::AddStateFlags / RemoveStateFlags pass each change on to the ridee (:1228-1244), so its flags are the own pc's
    /// while it rides.
    /// With m_ready 0 the ridee's own list's stun (:509-511, <see cref="RideeStunned"/>) shuts it.
    /// The ridee's states read the move keys through this gate while the pc rides: MyPC::vfunc_53 updates the pc's own move
    /// direction only when it does not ride (mypc.cpp:2941-2946) and the mount's StateIdle / StateWalk read their owner's,
    /// the ridee's, Unk_PCMove (stateidle.cpp:234, statewalk.cpp:223), so the riding move keys read through
    /// <see cref="RideeKeysBlocked"/> (MoveInput.Read) and the riding click move through <see cref="ClickedMoveBlocked"/>.
    /// </summary>
    public static bool RideeKeysBlocked => OwnDead() || Active || PhotoModeActive || !OwnCanAct || RideeStunned()
        || !OwnCameraAllowsMove();

    /// <summary>
    /// The interact key's gate, the field scene's read of action 0x493e2: a press in UISceneGamePlay::vfunc_14 (@0x141aca2b0,
    /// uiscenegame.cpp:1112-1115) and the held key in its HandleDebugHotkeys (@0x141aca870, :1428-1436) run the action key's
    /// current action (Unk_ActionKeyManager::ActivateCurrentAction / TryActivateCurrentAction) only for a local player that is
    /// not dead (PCBase::IsDead) and holds no state flag (PCBase::vfunc_63). The scene's key handlers run only while it is the
    /// current sub scene (0x620001d): the entity manager's key walk skips a scene that is not shown (FUN_1422d1c20,
    /// uiswfentitymanager.cpp:339), and SetSubScene hides UISceneGamePlay for every other one. So in the cut scene
    /// (UISceneGameCinematicCutScene, 0x6200041), the npc talk, the beauty shop or the screenshot scene no interactable of any
    /// kind (npc talk, portal, object, cube, reactor, lift, the others the poll offers) starts by the key; the cut scene's key
    /// group also holds the move channel (state flag 0x20), the flag term.
    /// </summary>
    public static bool InteractKeyRuns(int subScene, bool dead, uint ownStateFlags) =>
        !PhotoModeActive && !RequestsHeld && subScene == SubSceneId.Field && !dead && MoveGate.CanAct(ownStateFlags);

    /// <summary>
    /// CKeyTable::FUN_141431fc0 (@0x141431fc0, keytable.cpp:2620): m_nMode is not 0 (the attack channel of s_keyInput holds it at
    /// 0) and no held input. ExecuteActionKey, the quick slot item keys and FUN_14142bb10 ask it.
    /// </summary>
    public static bool ActionKeys => KeyInput.ActionKeyMode != 0 && !Active && !PhotoModeActive;
}
