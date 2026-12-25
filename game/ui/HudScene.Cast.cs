using System;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

// The own player's casts from the keyboard: the attack key and the quick slot keys.
public partial class HudScene
{
    readonly CastWorld castWorld = new();          // CSkillSystem's last cast time / skill, kept across casts
    bool castConstantsRead;                       // FUN_141769b70's three constants, read once (function statics)
    Ms2.Formats.World.SkillTable castMotions;      // the motion effects, the table the replayed casts read

    /// <summary>What the own skill state's motion controller reads (the remote casts' CastMove, RemoteLayer.Casts): the motion's
    /// movetype, keyMove, movedistance, moveangle and ignoreCollisionGroups, the skill's stateAttr, the record's m_kStart
    /// (<paramref name="dir"/>, MS2 axes) and its target distance (+0x74, <paramref name="targetDistance"/>: the auto target's,
    /// the step's rate over movedistance when set, CSkillRecord::FUN_141759b60, skillrecord.cpp:281-283). Zero motion data
    /// without the motion row.</summary>
    Ms2.Net.Replay.CastMove OwnCastMove(int skillId, int level, int motionIndex, System.Numerics.Vector3 dir, float targetDistance = 0)
    {
        castMotions ??= Ms2.Formats.World.SkillTable.For(assets.Packs);
        var st = castMotions.StateMove(skillId);
        var m = castMotions.Motion(skillId, level, motionIndex);
        return m == null
            ? new Ms2.Net.Replay.CastMove(0, 0, 0, 0, st.MoveType, st.MovingInMovekey, st.MagicControl, dir, TargetDistance: targetDistance)
            : new Ms2.Net.Replay.CastMove(m.MoveType, m.KeyMove, m.MoveDistance, m.MoveAngle, st.MoveType, st.MovingInMovekey, st.MagicControl, dir,
                m.IgnoreCollisionGroups, targetDistance);
    }
    // StateSkill's record and m_nAttack for the own cast whose sequence plays, the sequence, and the next point's text key time
    CastRecord ownCast;
    int ownAttack;
    string ownSequence;
    readonly ChargeSync ownSync = new();          // StateSkill's last sent mode 2 sync
    CastRecord ownQueued;                          // StateSkill's m_spCharge: the cooling press queued behind the running skill
    ulong ownStateStartMs;                         // when the own skill state began (StateSkill's m_nElapsed counts from it)
    double ownPointTime = -1;
    readonly SkillLoop ownLoop = new();            // StateSkill's continue loop fields
    // the sequence's "loopstart" / "loopend" times (FUN_141b6fe90 at speed 1), -1 without; the sequence time the text keys
    // were read up to
    float ownLoopStartKey = -1, ownLoopEndKey = -1;
    // a charging skill's "charging_attack" / "charging_combo" times (-1 without)
    float ownChargingAttackKey = -1, ownChargingComboKey = -1;
    readonly SkillStartTicks ownTicks = new();     // m_nStartTick and the combo ticks (stateskill.cpp:421, 767-769, 941, 1607)
    double ownKeyPos = -1;
    Func<int, bool> ownSkillUse;                   // the move states' own use check, one delegate
    SlotWorld ownHoldWorld;                        // the hold check's cast test world, taken once per state
    int? ownHoldFieldId;                           // the field ownHoldWorld was taken in
    static readonly SerialIds serialIds = new();   // GenerateSerialId's function static
    static readonly Random crtRandom = new();
    static readonly Func<int> crtRand = () => crtRandom.Next(0x8000);
    Func<long> nextSerial;
    readonly System.Collections.Generic.List<HitCandidate> hitObjects = new();
    readonly System.Collections.Generic.List<HitCandidate> hitQueried = new();
    readonly System.Collections.Generic.List<int> hitIds = new();

    /// <summary>
    /// A key press that gives a skill: MyPC's cast request (mypc.cpp:1690-1704) asks the key's quick slot for an item first
    /// (CKeyTable::GetQuickSlotItemUidByKey), else CKeyTable::GetSkillIdByKey (keytable.cpp:1452): the attack key's normal
    /// attack, or the skill of the quick slot the key is bound to on the current page (GetKeySkillId). A non-zero skill goes to
    /// the request (<see cref="CastOwn"/>). True when the key gave a skill.
    /// The key is read through Unk_PCMove::WasKeyPressed (@0x1416830b0, from MyPC::FUN_141526730), which gives nothing while
    /// Unk_PCMove::FUN_141683ef0 (@0x141683ef0) says no: it asks CInputKeyHandler::FUN_14116d7a0(0xf), so a focused text field
    /// of a movie (CUIService::IsTextFieldFocused) or the loading screen keeps the casts off (<see cref="Ms2.Ui.InputBlock"/>).
    /// The held item key (0x493e2) gives the held item's skill while m_n1050 is set (<see cref="CastHeldItemSkill"/>).
    /// The skill expansion keys are KeyTable's type 2 keys (CDynamicActionData::IsListed) and the guide's limit 8 on type 1 keys
    /// (notice 0x888), both set when the table is made; the item's own request field (the uid, request.item) goes with the
    /// quick slot's item (<see cref="SkillCast.Request"/>).
    /// </summary>
    bool CastKeys(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k || hudModel?.Keys == null) return false;
        bool tweenOnly = OwnKeysBlockedByStateFlagsOnly();
        if (!tweenOnly && Ms2.Ui.InputBlock.OwnKeysBlocked) return false;
        int sided = k.Location == KeyLocation.Unspecified ? 0 : IdOfKey(k);   // a left or right Ctrl, Shift, Alt or Windows key
        for (int dik = 1; dik < KeyIdEnd; dik++)
        {
            if (GodotKeyOfId(dik) != k.PhysicalKeycode || (sided != 0 && dik != sided)) continue;
            // a dialog's short key casts nothing (mypc.cpp:1799), nor a key the state flags hold; both still tween their slots
            if (tweenOnly || hudModel.Keys.IsShortKey(dik)) { TweenPressedSlots(dik); continue; }
            if (CastKey(dik) is { } r) return r;
        }
        return false;
    }

    /// <summary>One key of <see cref="CastKeys"/> (MyPC::vfunc_104, mypc.cpp:1687-1701): the item the key's shown quick slot finds
    /// (<see cref="QuickSlotEdit.KeyItemSkill"/>) refuses the press (false) or gives its skill; with none the key's skill. Null when
    /// the key gives no skill, true when it went to the request (<see cref="RequestOwn"/>, then <see cref="RouteOwn"/>).</summary>
    bool? CastKey(int dik)
    {
        TweenPressedSlots(dik);
        if (TryExecuteQuickSlotItemKey(dik)) return true;
        int k = KeyRequest(dik, out var r);
        if (k == 0) return null;
        if (k == 1) return false;
        framePress = r;                                  // FUN_141526730 takes the key just pressed first (mypc.cpp:1794-1808)
        framePressFrame = Engine.GetProcessFrames();
        if (r != null) RouteOwn(r);
        return true;
    }

    /// <summary>
    /// CKeyTable::FUN_14142bb10 (@0x14142bb10, keytable.cpp:917-1006): when a quick-slot key bound to an item is pressed,
    /// runs UseItem(item, 0) for any function item found in the bag (FishingRod, OpenInstrument, boxes, scrolls, ...),
    /// UGCMapOX host commands when absent from the bag, or notice 0xe6 when absent. Returns false for empty slots and
    /// non-function bag items so <see cref="KeyRequest"/> (MyPC::vfunc_104) casts their skill.
    /// </summary>
    bool TryExecuteQuickSlotItemKey(int dik)
    {
        if (hudModel?.Keys is not { } keys || playerInfo == null || hudModel.Tables == null) return false;
        int camMode = (field ?? FindField(this))?.CameraModeType ?? 2;
        if (!QuickSlotEdit.CanRunQuickSlotItemKeys(Ms2.Ui.InputBlock.ActionKeys, hudModel.HasLocalPlayer, OwnInCubeMode(), camMode, keys.IsShortKey(dik)))
            return false;
        int slotIdx = keys.FindQuickSlotIndexByKey(dik);
        if (slotIdx < 0) return false;
        var entry = playerInfo.ShownEntry(slotIdx);
        if (entry.ItemId == 0) return false;
        switch (QuickSlotEdit.ResolveQuickSlotItemKey(QuickSlotWorld(), entry.ItemId, entry.ItemUid, out var found, out var data))
        {
            case QuickSlotEdit.QuickSlotItemKeyOutcome.UseFunctionItem:
                UseBagItem(InventoryController.ToItem(found, hudModel.Tables.Items));
                return true;
            case QuickSlotEdit.QuickSlotItemKeyOutcome.UgcOxEvent:
                return ExecuteUgcOxSlotItem(data);
            case QuickSlotEdit.QuickSlotItemKeyOutcome.MissingItemNotice:
                SystemNoticeText(Ms2.Ui.Hud.MessageBoxData.Common(QuickSlotEdit.MissingItemNoticeId));
                return true;
            default:
                return false;
        }
    }

    /// <summary>MyPC::vfunc_104's first step for a key just pressed (mypc.cpp:1672-1681): past the cube mode, state 0x2f and
    /// a lift that skips vfunc_104 (as <see cref="KeyRequest"/>), UIMainPlayerInfo::FUN_1419f1c80 starts the icon tween of
    /// each quick slot the key is bound to (<see cref="Ms2.Ui.Hud.MainPlayerInfoController.StartPressedKeyTweens"/>), before
    /// and whatever the skill pick gives. Only presses come here, never the held keys' polls. 0 B (the key read is cached).</summary>
    void TweenPressedSlots(int dik)
    {
        if (playerInfo == null || SkillPickHeld()) return;
        if (GetTree().GetFirstNodeInGroup(Player.Group) is Player { PollsSkills: false }) return;
        tweenKey = dik;
        tweenKeyPressed ??= key => key == tweenKey;
        playerInfo.StartPressedKeyTweens(tweenKeyPressed);
    }
    int tweenKey;
    Func<int, bool> tweenKeyPressed;

    /// <summary>The own keys are held by the pc's state flags alone (<see cref="Ms2.Ui.InputBlock.OwnStateFlags"/>, the move
    /// gate Unk_PCMove::FUN_141683ef0, unit_141682f80.cpp:495: a message box's or modal dialog's key layer 0x20, the auto-find
    /// camera, lock-my-pc): the client's casts are off, but the slot tween is not. StateIdle::vfunc_8 runs State::vfunc_8, and so
    /// MyPC::vfunc_104 and its tween, before its vfunc_63 check (stateidle.cpp:224), and the tween's key read
    /// (CKeyTable::IsActionKeyPressed, keytable.cpp:1079, then MS2InputService::WasKeyPressedGated, ms2inputservice.cpp:263)
    /// asks only whether the app is active. A focused text field, the ensemble, the field's move cover, death, the stun and the
    /// talk still hold everything: the tween refuses on FUN_14116d7a0(0xf) and StateDead / StateStun / StateTalk have an empty
    /// vfunc_8.</summary>
    static bool OwnKeysBlockedByStateFlagsOnly() =>
        !Ms2.Ui.InputBlock.Active && !Ms2.Ui.InputBlock.OwnDead() && !Ms2.Ui.InputBlock.OwnStunned() && Ms2.Ui.InputBlock.OwnStateFlags() != 0
        && Ms2Godot.World.NpcTalk.Current?.Open != true;

    /// <summary>MyPC::vfunc_104 (mypc.cpp:1687-1729) for a key: 0 when it gives no skill, 1 when its quick slot item refuses,
    /// else 2 with the request's record in <paramref name="r"/> (null when the request refused).</summary>
    int KeyRequest(int dik, out CastRecord r)
    {
        r = null;
        if (hudModel?.Keys is not { } keys || SkillPickHeld()) return 0;
        // StateHit::vfunc_8 returns before State::vfunc_8 while the lift rises (statehit.cpp:180-181): no vfunc_104 at all
        if (GetTree().GetFirstNodeInGroup(Player.Group) is Player { PollsSkills: false }) return 0;
        var slots = hudModel.ServerKeys;
        castKeyWorld = QuickSlotWorld();
        castSlotItemUid ??= i => playerInfo?.SlotItemUid(i) ?? 0;
        // mypc.cpp:1689-1700: the key's quick slot item; a found item refuses or gives its skill
        int id = QuickSlotEdit.KeyItemSkill(castKeyWorld, keys.GetQuickSlotItemUidByKey(dik, playerInfo != null ? castSlotItemUid : null), out bool refused);
        if (refused) return 1;
        castKeyHeld = castKeyWorld.Weapon is { } h ? weaponActions.FindAction(h.Right, h.Left) : null;
        if (id == 0) id = keys.GetSkillIdByKey(dik, castKeyWorld.HasPc, CastAttackSkill, CastHeldItemSkill, slots);
        if (id == 0) return 0;
        // mypc.cpp:1682-1685: the compact pick comes first, and with one the key pick is not asked (the request's key is 0);
        // inside the skill state the pick runs with m_nCastAllowed 1 (stateskill.cpp:638-639), so a cooling tab skill is picked
        if (CompactPick(false, OwnSkillStateRuns()) is var cp && cp != 0) { r = RequestOwn(CompactWorld(), cp, compactHeld, 0); return 2; }
        r = RequestOwn(castKeyWorld, (uint)id, castKeyHeld, dik);
        return 2;
    }

    /// <summary>MyPC::vfunc_104 gives no skill in cube mode and in the instrument state (mypc.cpp:1673-1676,
    /// <see cref="Ms2.Ui.CubeCraftState.HoldsSkillPick"/>): while a lifted object is carried or an instrument is played the keys
    /// cast nothing. 0 B.</summary>
    bool SkillPickHeld() => (Net.LiveSession.Instance?.CubeCraft ?? noCraft).HoldsSkillPick(OwnCurStateId());
    static readonly Ms2.Ui.CubeCraftState noCraft = new();

    /// <summary>MyPC::IsInCubeMode, which CKeyTable::FUN_14142bb10 asks alone (keytable.cpp:924): a slot's item is still used
    /// while an instrument is played.</summary>
    static bool OwnInCubeMode() => Net.LiveSession.Instance is { CubeCraft.InCubeMode: true };

    // keytable.cpp:1460 reads MyPC::GetCurStateId at the pick (StateSwim 0x1b / StateSwimDash 0x1c give the swim dash skill)
    Func<int> CastAttackSkill => castAttackSkill ??= () =>
    {
        castWorld.StateId = OwnCurStateId();
        return (int)SkillCast.AttackKeySkill(castKeyWorld, castWorld, castKeyHeld, weaponActions, castKeyWorld.RightHandSkill);
    };

    /// <summary>GetSkillIdByKey's 0x493e2 key (keytable.cpp:1466-1471): with m_n1050 set and an item held, the held item's skill
    /// (FUN_14053dc90); else null, and the key reads its own slot.</summary>
    Func<int?> CastHeldItemSkill => castHeldItemSkill ??= () =>
        Net.LiveSession.Instance is { HeldItem: { Held: true, CastFlag: true } } live ? HeldObjectSkill(live) : null;
    Func<int?> castHeldItemSkill;

    /// <summary>MyPC::GetCurStateId: the live session's (<see cref="Net.LiveSession.OwnCurStateIdNow"/>), offline the body's
    /// <see cref="Player.ClientStateId"/>; 0 without a player. 0 B.</summary>
    int OwnCurStateId()
    {
        if (Net.LiveSession.Instance is { } live && live.OwnCurStateIdNow is var s && s >= 0) return s;
        return player != null && IsInstanceValid(player) ? player.ClientStateId : 0;
    }
    /// <summary>The own glide's hooks: StateGlide::vfunc_3's no-fly buff (AdditionalCliList::FUN_140970a00) and the height
    /// limit's ShowSystemNotice(GetStringCommonByKey("s_err_skill_maximum_Height"), 1, 1) (stateglide.cpp:126-127, :362-363).</summary>
    void WireOwnGlide(Player me)
    {
        me.GlideNoFly ??= () => ownBuffs?.NoFly == true;
        me.GlideHeightNotice ??= () => SystemNoticeText(Ms2.Ui.Hud.MessageBoxData.CommonByKey("s_err_skill_maximum_Height"));
    }

    /// <summary>The own climbing is learnt, for a wall met in the air (<see cref="Player.ClimbLearnt"/>).</summary>
    bool OwnClimbLearnt() => SkillCast.StateSkillLearnt(SkillCast.ClimbState, EnsureSlotJobs());

    /// <summary>What MyPC::FUN_141527650 reads (<see cref="StateSkillGate"/>): the state, the field's climb / fly flags, the
    /// GM level, and the climb wall and hold target tests on the own body. 0 B after the first call.</summary>
    StateSkillGate OwnStateSkillGate(Player me, Net.LiveSession live)
    {
        var g = ownStateGate ??= new StateSkillGate();
        g.CurState = OwnCurStateId();
        g.FieldCheckClimb = slotField?.CheckClimb ?? true;
        g.FieldCheckFly = slotField?.CheckFly ?? false;
        g.GmLevel = ChatLog?.GmLevel() ?? 0;
        ownGatePlayer = me;
        ownGateLive = live;
        g.ClimbTarget = ownGateClimb ??= () => ownGatePlayer != null && IsInstanceValid(ownGatePlayer) && ownGatePlayer.ClimbSkillTarget;
        g.HoldTarget = ownGateHold ??= () => ownGateLive?.HoldTargetInReach() ?? false;
        return g;
    }
    StateSkillGate ownStateGate;
    Player ownGatePlayer;
    Net.LiveSession ownGateLive;
    Func<bool> ownGateClimb, ownGateHold;

    CastRecord framePress;                         // this frame's key press record (CastKey), for the state's end
    ulong framePressFrame = ulong.MaxValue;

    /// <summary>
    /// A clicked quick slot (SkillSlot::vfunc_13, skillslot.cpp:448): WorldService::FUN_141bc9fd0 (worldservice_1.cpp:724)
    /// queues its key (<see cref="Ms2.Ui.ClickedKeyQueue"/>); a slot without a key gives FUN_14092f4e0's skill
    /// (<see cref="QuickSlotEdit.UseSkillById"/>) to the cast request.
    /// </summary>
    void ClickedSlotKey(int dik) => clickedKeys.Queue(dik);

    /// <summary>The clicked keys (WorldService m_9d0); static as the key state <see cref="KeyIdDown"/> reads.</summary>
    static readonly Ms2.Ui.ClickedKeyQueue clickedKeys = new();
    Func<int, bool> clickedKeyDown, clickedQuickSlotKey;
    Action<int> clickedPress, clickedRelease;

    /// <summary>
    /// WorldService::OnTick's FUN_141bcd960 @0x141bcd960 (worldservice_1.cpp:5722-5745, :9583): the queued keys are injected
    /// (<see cref="Ms2.Ui.ClickedKeyQueue.Tick"/>). An injected press is read like a typed one through Unk_PCMove::WasKeyPressed,
    /// so it casts nothing while the pc holds a state flag or is stunned (FUN_141683ef0, unit_141682f80.cpp:507-511,
    /// <see cref="Ms2.Ui.InputBlock.ClickedKeyBlocked"/>), else it goes the key's way (<see cref="CastKey"/>); the key stays
    /// down (<see cref="KeyIdDown"/>) until its release at the next tick. 0 B with nothing queued. The press injects nothing
    /// while the window has no focus (CInputKeyHandler::InjectKeyPress / MS2InputService::InjectKeyPress's g_bAppActive test,
    /// unit_14116d540_inputkeyhandler.cpp:312, ms2inputservice.cpp:391), and a combo key goes in as its two pad keys
    /// (InjectComboKeyPress, ms2inputservice.cpp:558-573), recorded only with a pad (<see cref="Ms2.Ui.ClickedKeyQueue.InjectRecords"/>).
    /// </summary>
    void TickClickedKeys()
    {
        if (clickedKeys.Empty) return;
        clickedKeyDown ??= KeyIdDown;
        clickedQuickSlotKey ??= k => hudModel?.Keys?.IsQuickSlotKey(k) == true;
        clickedPress ??= k => { if (!Ms2.Ui.InputBlock.ClickedKeyBlocked) CastKey(k); };
        clickedRelease ??= _ => { };
        clickedKeys.AppActive = Ms2Godot.Movement.MoveInput.IsAppActive;   // g_bAppActive
        clickedKeys.PadPresent = Ms2.Ui.PadInput.Shared.Present;                 // m_spGamePad
        clickedKeys.Tick(clickedKeyDown, clickedQuickSlotKey, clickedPress, clickedRelease);
    }

    /// <summary>
    /// Unk_Inventory::FUN_140a635f0 (inventory.cpp:1379), a double-clicked bag item without a function: a type 2, skill or ride
    /// item casts FUN_141769320's skill (<see cref="QuickSlotEdit.ItemSkillId"/>) at level 1, after MyPC::FUN_141526c80's swap,
    /// with the item uid on the record (request.item): CreateSkillRecord directly (<see cref="SkillCast.ItemRequest"/>), not
    /// the quick slot chain (CSkillSystem::FUN_141764e30), then the record to the state (<see cref="RouteOwn"/>, the port's
    /// MyPC::vfunc_102); a ride item's record reaches the ride item use.
    /// </summary>
    /// <summary>UseStateSkill kind 0x26's pet branch (stateskill.cpp:2018-2019): MyPC::FUN_14152aa90(item, 0) for the record's
    /// bag item (a pet item on a keyed quick slot, <see cref="RideItemUse.StateSkillItemKind"/>).</summary>
    void StateSkillPet(long uid) => UseBagPet(uid, false);

    /// <summary>MyPC::FUN_14152aa90(item, bConfirmed) for the bag item <paramref name="uid"/> (FindItemByUid) through the
    /// session (InventoryController.UsePetItem, the bag dialog's use), its bind box on the box layer. False when the bag has no such item.</summary>
    bool UseBagPet(long uid, bool confirmed)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || hudModel == null) return false;
        if (live.Items.Get(uid) is not { } e || InventoryController.ToItem(e, hudModel.Tables.Items) is not { } item) return false;
        InventoryController.UsePetItem(hudModel, item, confirmed, (i, c, b) => live.UsePetItem(i.Uid, c, b), MessageBoxQueue.Show);
        return true;
    }

    /// <summary>UIMessageBox::HandleSummonBindPetButton (uimessagebox.cpp:1669-1686) past the record test, with the bag's item:
    /// no local player, false; the yes uses the item confirmed (false when the bag has none); else true.</summary>
    bool ConfirmBagBindPet(long uid, int button) => hudModel is { HasLocalPlayer: true } && (button != 0 || UseBagPet(uid, true));

    /// <summary>
    /// Unk_Inventory::FUN_140a635f0 (inventory.cpp:1379-1400), a used bag item's skill: its record goes to MyPC::vfunc_102
    /// (<see cref="UseOwnRecord"/>) directly, also while the own skill state runs (not StateSkill::FUN_1417eeb10's press).
    /// </summary>
    bool CastItemSkill(Ms2.Ui.Items.Item item)
    {
        if (item == null) return false;
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return false;
        // :1383, the guide's item limit (IsRestricted(8)) refuses with its notice after the player and before the item's type
        if (hudModel?.Keys?.ShortcutsRestricted?.Invoke() == true) { hudModel.Keys.ShortcutsRestrictedNotice?.Invoke(); return false; }
        if (item.Data is not { Type: 2 or 5 or 9 } data || item.Uid == 0) return false;
        var w = QuickSlotWorld();
        int skill = QuickSlotEdit.ItemSkillId(w, data);
        if (skill == 0) return false;
        var req = OwnCastRequest(me, 0, 1, 0);
        FillCastWorld(w, me, false);   // the bag's use runs outside any state's input step: the ctor's flags
        var res = SkillCast.ItemRequest(w, castWorld, req, (uint)skill, item.Uid);
        if (res.Record is { } r) return UseOwnRecord(me, r);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: item skill {skill} refused, reason {res.Why}{(res.Notice != null ? " " + res.Notice : "")}");
        if (SkillCast.ShowsRefusal(castWorld, res.Why)) ShowCastRefusal(res.Why);
        return false;
    }

    /// <summary>FUN_140a5e2e0(id) then <see cref="CastItemSkill"/>, not for an expired item (CItem::FUN_140528980).</summary>
    bool UseUsableItemSkill(int itemId)
    {
        if (BagFirstById(itemId) is not { } item || Ms2Godot.Net.LiveSession.Instance is not { } live) return false;
        long now = live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return live.Items.Get(item.Uid) is { } e && !(e.ExpiryTime > 0 && e.ExpiryTime <= now) && CastItemSkill(item);
    }

    /// <summary>The center notice and system sound of a refused cast (FUN_141769440: FUN_141275260(id, 1, 0) or
    /// ShowSystemNotice, and the sound), the texts and sounds of <see cref="CastNotice.Of"/>; a reason without a notice shows nothing. Shared by the own cast, the
    /// item cast and the compact pick.</summary>
    void ShowCastRefusal(int why) => ShowCastNotice(CastNotice.Of(why), why);

    /// <summary>A refusal's notice: the text (and for the not-learnt skill, the sound) of <see cref="SkillCast.NoticeOf"/>.
    /// <paramref name="preGate"/>: the two FUN_141764e30 notices are ShowSystemNotice(text, 1, 1) (the warning line and its chat line),
    /// the reason notices the center line, on the global client most with the chat line (<see cref="CastNotice.Logged"/>).</summary>
    void ShowCastNotice(CastNotice.Notice n, int why = 0, bool preGate = false)
    {
        if (!n.Shows) return;
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: refusal notice {why} {n.Key} shown");
        // FUN_141275260 / BlockFormat: the stringcommon text of the id; 29 and 32: GetStringCommonByKey
        string text = n.Key != null ? Ms2.Ui.Hud.MessageBoxData.CommonByKey(n.Key) : Ms2.Ui.Hud.MessageBoxData.Common(n.StringId);
        if (preGate || CastNotice.Logged(why, hudModel.Tables.Skills.Skills.IsGms2)) SystemNoticeText(text);
        else if (!string.IsNullOrEmpty(text)) ShowSystemText(text);
        if (n.Sound != null) FieldAudio.Instance?.PlayUi(n.Sound);
    }

    /// <summary>A request of the own pc (the Unk_InventorySkillRequest ctor: a new cast id, the server tick) at the body's
    /// point, facing and rotation, with the key.</summary>
    static CastRequest OwnCastRequest(Player me, uint skillId, ushort level, int key)
    {
        var g = me.GlobalPosition;
        float rotZ = me.FacingRotZ, rad = Mathf.DegToRad(rotZ);
        return new CastRequest(skillId, level, Net.LiveSession.NewCastId(), Net.LiveSession.CastTick())
        {
            Position = new System.Numerics.Vector3(g.X, -g.Z, g.Y),
            Direction = new System.Numerics.Vector3(MathF.Sin(rad), -MathF.Cos(rad), 0),
            RotZ = rotZ,
            Key = key,
        };
    }

    /// <summary>
    /// A clicked quick slot without a key (SkillSlot::vfunc_13, skillslot.cpp:423-445): after its checks
    /// (<see cref="SkillSlotState.Click"/>) it calls FUN_14092f4e0(GetSkillId()) (skillslot.cpp:444), the same skill by id as
    /// <see cref="UseSkillById"/>: the bag item's skill through FUN_140a62d30 (no MyPC::FUN_141526c80 swap, unlike the
    /// double-clicked item's FUN_140a635f0), else the job skill. No key read is made, so Unk_PCMove::FUN_141683ef0 (vfunc_63,
    /// the stun) is not asked: a held state flag does not refuse it; vfunc_102's FUN_141525580 (states 0x2b / 0x2f, the
    /// 0x20 state's FUN_1417cd060, mypc.cpp:2434-2443) does (<see cref="OwnUseAllowed"/>). The record goes to vfunc_102
    /// (<see cref="UseOwnRecord"/>) directly, also while the own skill state runs: StateSkill::FUN_1417eeb10's press filter
    /// (stateskill.cpp:2996-3016) is only on the key route.
    /// </summary>
    void ClickedSlotSkill(uint skillId)
    {
        UseSkillById(skillId);
    }

    /// <summary>
    /// The record part of MyPC::FUN_141525480 @0x141525480 (mypc.cpp:2379-2387, <see cref="SkillCast.OwnUse"/>): a request of
    /// the own pc without a key, CreateSkillRecord's refusal notice (FUN_141769440 with m_nShowError) on a refusal. It is not
    /// asked from the skill state's input step, so a cooling skill is refused with its notice. The record, or null.
    /// </summary>
    CastRecord RequestOwnUse(Player me, SlotWorld w, uint skillId, bool remap)
    {
        var req = OwnCastRequest(me, 0, 1, 0);
        FillCastWorld(w, me, false);
        var res = SkillCast.OwnUse(w, castWorld, req, skillId, remap);
        if (res.Record is { } r) return r;
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {skillId} refused, reason {res.Why}");
        if (SkillCast.ShowsRefusal(castWorld, res.Why)) ShowCastRefusal(res.Why);
        return null;
    }
    /// <summary>
    /// FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:314-335), the skill by id of a clicked keyless quick slot
    /// (<see cref="ClickedSlotSkill"/>) and of CFishingManager::Update's bait (fishingmanager.cpp:993):
    /// <see cref="QuickSlotEdit.UseSkillById"/> with Unk_Inventory::FUN_140a62d30 (inventory.cpp:1310-1329) as the item use
    /// (<see cref="UseInventoryItemSkill"/>, the guide's item limit IsRestricted(8) with notice 2184 =
    /// <c>ShortcutsRestrictedNotice</c>) and MyPC::FUN_141525480 (:320-331) as the job skill, which runs whenever the item use
    /// gives 0.
    /// </summary>
    void UseSkillById(uint skillId)
    {
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
        var w = QuickSlotWorld();
        QuickSlotEdit.UseSkillById(w, skillId,
            itemRestricted: () => hudModel?.Keys?.ShortcutsRestricted?.Invoke() == true,
            restrictedNotice: _ => hudModel?.Keys?.ShortcutsRestrictedNotice?.Invoke(),
            useItem: item => UseInventoryItemSkill(me, w, item.Uid, skillId),
            useJob: remap => RequestOwnUse(me, w, skillId, remap) is { } r && UseOwnRecord(me, r));
    }

    SlotWorld castKeyWorld;
    WeaponAction castKeyHeld;
    Func<int> castAttackSkill;
    Func<int, long> castSlotItemUid, castKeyItemUid;
    Func<long, bool?> castItemAtLevel;

    /// <summary>
    /// CSkillSystem::FUN_141764e30 for the own player (<see cref="SkillCast.Request"/>) at MyPC::GetSkillLevel, then
    /// MyPC::vfunc_102 @0x141521fc0 (mypc.cpp:1146-1234): FUN_141525580's refusals and ride off (<see cref="OwnUseAllowed"/>),
    /// the cooldown gate (<see cref="SkillCast.CooldownGate"/>), the mode 0 send, FUN_141766cc0's reuse record, the record's
    /// motion on the own body, the cast's cooldown (FUN_141525ff0) and the charge use (OnRechargeSkillUsed), then the motion
    /// effect.
    /// The pet bag lookup of a storage item record (:1172-1174, m_bStorageItem) is <see cref="ItemSkillBind.Find"/>.
    /// NotifyUseSKill (:1206) is <see cref="SkillCast.NotifyUse"/> (the guide's UseSkill trigger). CDPSMeterSystem::AddSkillUse
    /// (:1210) is the developer-only log (only the GfxDebug.m2d DPS dialog starts it), nothing to port. A level with a sequence
    /// plays it on the ridee while riding (PCBase::vfunc_59, <see cref="Player.PlaySkillSequence"/>); a level without one forces
    /// the ridee's or the PC's sync (Ridee::FUN_141706650 / MyPC::FUN_141524a80 (true), :1220-1224, <see cref="Player.ForceSyncStep"/>);
    /// its StateSkill::FireFirstAttack (:1225) is <see cref="FireOwnAttack"/>.
    /// <paramref name="key"/>: the key id of the press (kReq.m_n34, mypc.cpp:1690-1729), 0 for a clicked slot without a key;
    /// the record keeps it (m_nA4, skillrecord.cpp:192) for the charging skill's release (<see cref="TickOwnSync"/>).
    /// </summary>
    void CastOwn(SlotWorld w, uint skillId, WeaponAction held, int key)
    {
        if (RequestOwn(w, skillId, held, key) is { } r) RouteOwn(r);
    }

    /// <summary>The request part of <see cref="CastOwn"/>: the key-down skill's hold limit (<see cref="HeldKeyPoll.HeldTooLong"/>,
    /// mypc.cpp:1711-1726, a silent refusal), then CSkillSystem::FUN_141764e30; the record, or null when refused.</summary>
    CastRecord RequestOwn(SlotWorld w, uint skillId, WeaponAction held, int key)
    {
        if (Net.LiveSession.Instance is { TaxiHoldsSkill: true }) return null;   // the client never calls vfunc_104 in 0x66-0x6a (statetaxicalldata.cpp:304)
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return null;
        var level = w.Jobs?.SkillLevel(skillId) ?? 1;
        var d = w.Tables.GetSkillData(skillId);
        var lv = d?.GetLevelData(level);
        slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs);
        if (lv != null && heldKeys.HeldTooLong(d, key, (uint)Net.LiveSession.CastTick(),
                (uint)slotConstants.Int("KeyIsDownSkill_MaxDurationTick", 30000))) return null;
        // mypc.cpp:1728: MyPC::FUN_141526c80, the changeSkill swap, before CSkillSystem::FUN_141764e30
        if (SkillCast.OwnSkill(w, ref skillId, ref level, out bool hasSequence, me.PollsSequenceSkills))
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {d.Id} level {lv.Level} changed to skill {skillId} level {level}");
        var req = OwnCastRequest(me, skillId, level, key);
        req.HasSequence = hasSequence;
        FillCastWorld(w, me, OwnSkillStateRuns());
        castSlotItemUid ??= i => playerInfo?.SlotItemUid(i) ?? 0;
        castKeyItemUid ??= k => hudModel?.Keys?.GetQuickSlotItemUidByKey(k, playerInfo != null ? castSlotItemUid : null) ?? 0;
        castItemAtLevel ??= uid => Net.LiveSession.Instance?.ItemAtOwnLevel(uid);
        var res = SkillCast.Request(w, castWorld, req, _ => SkillCast.NormalAttackSkillId(held, weaponActions, w.RightHandSkill),
            key != 0 ? castKeyItemUid : null, castItemAtLevel);
        if (res.First != 0) ShowCastNotice(SkillCast.FirstNoticeOf(castWorld, res), res.First);
        if (res.Record is not { } r)
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {skillId} refused, reason {res.Why}{(res.Notice != null ? " " + res.Notice : "")}");
            ShowCastNotice(SkillCast.NoticeOf(castWorld, res), res.Why, res.Notice != null);
            return null;
        }
        return r;
    }

    /// <summary>What CreateSkillRecord reads of the own pc now (<see cref="CastWorld"/>), and its aim; <paramref name="skillState"/>
    /// is a request from the own skill state's input step (<see cref="SkillCast.InputStep"/>: no notice, a cooling skill let
    /// through to be queued).</summary>
    void FillCastWorld(SlotWorld w, Player me, bool skillState)
    {
        SkillCast.InputStep(castWorld, skillState);
        SkillCast.OwnDead(w, Net.LiveSession.Instance?.Me);     // FUN_14176a380's 0xc on PCBase::IsDead
        var sp = me.Velocity;
        castWorld.Jumping = me.State == Player.MoveState.Jump;
        castWorld.Rising = sp.Y > 0;
        // vfunc_99(0) (pcbase.cpp:2544-2556): the fall timer past 100 ms more than 30 above the ground, in any state (the jump
        // too); on a climb wall it runs from the first climb move off the ground (StateClimb::MoveByPhase, state.cpp:1433-1491),
        // so a sequence skill cast high on a wall is refused (FUN_141769b70, skillslot.cpp:3031-3033). In a jump the
        // EnableSkillJumpDown constant (m_kFlyCast, 1 on both data sets) lets it through (:3027-3029).
        if (!castConstantsRead)
        {
            castWorld.ReadConstants(slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs));
            castConstantsRead = true;
        }
        SkillCast.OwnFalling(castWorld, me.SwingFalling);
        castWorld.GameTime = Time.GetTicksMsec() / 1000.0;
        if (Net.LiveSession.Instance != null) castWorld.KeyItemPresent = ownKeyItemPresent ??= OwnKeyItemPresent;
        // vfunc_100(rec, 1), skillslot.cpp:2178: the same-skill keep (pcbase.cpp:2575-2591), then the auto target from it
        castWorld.Aim = ownAutoTarget ??= rec => AimOwn(rec, true);
    }

    /// <summary>
    /// StateSkill::FUN_1417f0570 @0x1417f0570 (stateskill.cpp:2161) for the own skill state: the running record's auto change
    /// (<see cref="SkillCast.AutoChangePoll"/>), which sets the window's m_b11d / m_b11e; null for none. 0 B for a running
    /// skill without an autoChange or with its window closed. With <paramref name="afterPress"/>, the key step after a press
    /// this frame (<see cref="SkillCast.AutoChangePoll.AfterPress"/> of <see cref="framePress"/>).
    /// </summary>
    CastRecord OwnAutoChange(int kind, bool afterPress = false)
    {
        if (ownCast == null || player == null || !SkillFollow.AutoChangeWanted(ownCast, kind, ownWindow)) return null;
        var w = OwnPollWorld();
        FillCastWorld(w, player, true);   // FUN_1417f0570 runs in the skill state's key step and end poll
        ownAutoCastId ??= Net.LiveSession.NewCastId;
        ownAutoTick ??= Net.LiveSession.CastTick;
        return afterPress
            ? ownAuto.AfterPress(framePress, w, castWorld, ownCast, ref ownWindow, ownAutoCastId, ownAutoTick)
            : ownAuto.Get(w, castWorld, ownCast, kind, ref ownWindow, ownAutoCastId, ownAutoTick);
    }

    /// <summary>FUN_1417eeb10 (stateskill.cpp:3008-3015) with no record polled: the auto change FUN_1417f0570(0) as the
    /// press would go (<see cref="OwnPress"/>). The same record queued again is left as it is (the per-frame chain runs).</summary>
    void OwnAutoPress(bool afterPress = false)
    {
        var r = OwnAutoChange(0, afterPress);
        if (r == null || r == ownNext) return;
        OwnPress(r, false);
    }

    readonly SkillCast.AutoChangePoll ownAuto = new();
    Func<long> ownAutoCastId;
    Func<int> ownAutoTick;

    /// <summary>
    /// Where a requested record goes: while the own skill state's sequence runs, StateSkill::FUN_1417eeb10
    /// (stateskill.cpp:2996-3016) makes it the state's next cast (<see cref="OwnPress"/>); after the sequence's end, while the
    /// state holds on, FUN_1417ee120 takes it at its next step (m_spNext); else MyPC::vfunc_102 (<see cref="UseOwnRecord"/>).
    /// </summary>
    void RouteOwn(CastRecord r, bool log = true)
    {
        if (OwnSkillStateRuns())
        {
            // an attached record still runs the key poll (FUN_1417eeb10(false), stateskill.cpp:640) before the chain's
            // FUN_1417f0230 (:641, :3003); a press is not asked when the queued hold attack overwrites it this frame
            if (ownCast is { Attached: true } attached && !HoldAttack.KeyPollRuns(ownNext is { Attached: true }, HoldAttackChainOpen(attached))) return;
            if (ownEnded) ownNext = r;
            else OwnPress(r, log);
            return;
        }
        if (GetTree().GetFirstNodeInGroup(Player.Group) is Player me) UseOwnRecord(me, r);
    }

    /// <summary>
    /// StateSkill::FUN_1417eeb10 @0x1417eeb10 (stateskill.cpp:2996-3016) for a press while the own skill state runs: a record
    /// <see cref="SkillFollow.MayFollow"/> (FUN_1417eed70) lets follow becomes the state's next cast (m_spNext, a later
    /// accepted press replacing it), started by <see cref="TryChainOwn"/> (FUN_1417ef4a0) now for a chain type, else at the
    /// combo keys or the sequence's end; any other press is dropped, so the running motion is not restarted by its own key.
    /// With no record polled the auto change goes instead (<see cref="OwnAutoPress"/>, :3009).
    /// A record attached to an actor (m_nB0) also polls FUN_1417f0230 (:3003) after the keys, its record over theirs
    /// (<see cref="PollHoldAttack"/>, <see cref="HoldAttack.KeyPollRuns"/>).
    /// A press this frame that the request refused polls the auto change too (<see cref="SkillCast.AutoChangePoll.AfterPress"/>).
    /// A record accepted in a motion other than the last stays the next cast until that motion ends: the end casts the next
    /// motion instead (FUN_1417ee120 :2965-2980, <see cref="OwnNextMotion"/>, m_spNext left), whose state enter drops it
    /// (StateSkill::vfunc_2 :488 -> FUN_1417f0940 :2211 m_spNext = 0, <see cref="StartOwnAttacks"/>); a chain type started it
    /// before (<see cref="TryChainOwn"/>).
    /// </summary>
    bool OwnPress(CastRecord r, bool log = true)
    {
        var w = OwnPressWindow();
        if (!SkillFollow.MayFollow(ownCast, r.Skill, w, hudModel.IsFeatureEnabled(0xca), ref ownChainType))
        {
            if (log) GD.Print($"cast: skill {r.Skill.Id} pressed while skill {ownCast.Skill.Id} runs, dropped");
            return false;
        }
        ownNext = r;
        if (ownChainType != 0) TryChainOwn(ownCast);
        return true;
    }

    /// <summary>The combo flags with the running key held (IsKeyDown, :3043) and m_fChargeTime 0 (:3041), as MayFollow reads them.</summary>
    SkillFollow.Window OwnPressWindow()
    {
        var w = ownWindow;
        w.KeyHeld = CastKeyDown(ownCast.Key);
        w.ChargeTimeZero = MathF.Abs(ownLoop.ChargeTime) < 1e-06f;
        return w;
    }

    /// <summary>
    /// StateSkill::vfunc_8 @0x1417e6990 (stateskill.cpp:633-641) each frame while the own sequence runs: FUN_1417eeb10 polls
    /// MyPC::vfunc_104 with bAuto (mypc.cpp:1668), so a key held down (<see cref="PollOwnKey"/>) gives a record each frame as
    /// a press would (<see cref="OwnPress"/>): holding the attack key queues the basic attack again at each window, and it
    /// chains at "selfcombo" or the end. A press this frame went its way already (<see cref="CastKeys"/>). The client makes a
    /// record per frame; here the request is settled without one (<see cref="PeekKey"/>) and a record is made only when it comes
    /// to something else than the queued next cast or than the refusal in the same window (<see cref="HeldAsk"/>): a held key
    /// casts once its sp, ep, hp, silence, cooldown or fall no longer refuses it, and its skill takes the place of the normal
    /// attack queued for it. 0 B/frame while nothing changes.
    /// </summary>
    void PollOwnPress()
    {
        if (ownCast is { Attached: true } attached)
        {
            // FUN_1417eeb10(false) then FUN_1417eeb10(true) (stateskill.cpp:640-641): the key poll, then the chain's record
            // over it (HoldAttack.KeyPollRuns)
            bool chainOpen = HoldAttackChainOpen(attached);
            if (HoldAttack.KeyPollRuns(ownNext is { Attached: true }, chainOpen)) PollOwnKeys();
            if ((object)ownCast == attached && OwnSkillStateRuns()) PollHoldAttack(attached, chainOpen);
            return;
        }
        PollOwnKeys();
    }

    /// <summary>FUN_1417eeb10(false)'s key poll (MyPC::vfunc_104) of <see cref="PollOwnPress"/>.</summary>
    void PollOwnKeys()
    {
        if (framePressFrame != Engine.GetProcessFrames())
        {
            // mypc.cpp:1682: the compact pick first; with one the key pick is not asked
            var cw = OwnPressWindow();
            var cr = CompactPress(cw, out bool picked);
            if (picked)
            {
                if (cr == null) OwnAutoPress();
                else if (cr != ownQueued)
                {
                    if (!OwnSkillStateRuns() || !OwnPress(cr, false)) ownAsk.Refuse(0, compactAsked, ownCast, cw, compactAskedAs, false);
                    else ownAsk.Queue(cr, compactAskedAs);
                }
                return;
            }
        }
        int dik = PollOwnKey(out bool pressed);
        if (pressed)
        {
            OwnAutoPress(afterPress: true);   // a press the request refused (stateskill.cpp:3009)
            return;
        }
        if (dik == 0) { OwnAutoPress(); return; }
        var s = OwnKeySkill(dik);
        if (s == null) { OwnAutoPress(); return; }
        var o = PeekKey(dik);
        var w = OwnPressWindow();
        switch (ownAsk.Next(dik, s, ownCast, w, ownNext, o))
        {
            case HeldAsk.Step.Keep: return;
            case HeldAsk.Step.Auto: OwnAutoPress(); return;
        }
        KeyRequest(dik, out var r);
        if (r == null)
        {
            ownAsk.Refuse(dik, s, ownCast, w, o, true);
            OwnAutoPress();
            return;
        }
        if (!OwnSkillStateRuns() || !OwnPress(r, false)) ownAsk.Refuse(dik, s, ownCast, w, o, false);
        else ownAsk.Queue(r, o);
    }

    readonly HeldAsk ownAsk = new();                // the held key's (and the compact pick's) last request in the skill state
    WeaponAction peekHeld;
    SlotWorld peekWorld;
    Func<int, int> peekNormalAttack;
    Func<int, long> peekSlotItemUid, peekKeyItemUid;

    /// <summary>What <see cref="KeyRequest"/>'s key pick comes to now, with no record, no aim and no notice. 0 B.</summary>
    SkillCast.Outcome PeekKey(int dik)
    {
        if (hudModel?.Keys is not { } keys || SkillPickHeld() || player is not { PollsSkills: true }) return default;
        var w = OwnPollWorld();
        peekSlotItemUid ??= i => playerInfo?.SlotItemUid(i, ownPollWorld) ?? 0;
        int id = QuickSlotEdit.KeyItemSkill(w, keys.GetQuickSlotItemUidByKey(dik, playerInfo != null ? peekSlotItemUid : null), out bool refused);
        if (refused) return default;
        if (id == 0) id = OwnKeySkillId(dik);
        return id == 0 ? default : PeekOwn(w, (uint)id, ownPollHeld, dik);
    }

    /// <summary>What <see cref="RequestOwn"/> comes to now, with no record, no aim and no notice. 0 B.</summary>
    SkillCast.Outcome PeekOwn(SlotWorld w, uint skillId, WeaponAction held, int key)
    {
        if (player == null || Net.LiveSession.Instance is { TaxiHoldsSkill: true }) return default;
        var d = w.Tables.GetSkillData(skillId);
        slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs);
        if (d?.GetLevelData(w.Jobs?.SkillLevel(skillId) ?? 1) != null && heldKeys.HeldTooLong(d, key, (uint)Net.LiveSession.CastTick(),
                (uint)slotConstants.Int("KeyIsDownSkill_MaxDurationTick", 30000))) return default;
        FillCastWorld(w, player, OwnSkillStateRuns());
        peekWorld = w; peekHeld = held;
        peekNormalAttack ??= _ => SkillCast.NormalAttackSkillId(peekHeld, weaponActions, peekWorld.RightHandSkill);
        peekKeyItemUid ??= k => hudModel?.Keys?.GetQuickSlotItemUidByKey(k, playerInfo != null ? peekSlotItemUid : null) ?? 0;
        castItemAtLevel ??= uid => Net.LiveSession.Instance?.ItemAtOwnLevel(uid);
        return ownAsk.Peek(w, castWorld, skillId, key, player.PollsSequenceSkills, peekNormalAttack, peekKeyItemUid, castItemAtLevel);
    }

    readonly HeldKeyPoll heldKeys = new();          // MyPC m_map17c0, m_n15ec / m_n15f0
    readonly System.Collections.Generic.List<int> boundKeys = new();
    Func<int, bool> pollKeyDown, pollNoPress, pollShortKey;
    Func<int, SkillData> pollKeySkill, pollAutoKeySkill;
    /// <summary>
    /// The own hands changed: a held item taken or let go (PC::FUN_14165f1f0, pc.cpp:3447, :3457) or a worn item put on or off
    /// (PC::vfunc_127 / vfunc_128, pc.cpp:1400-1427, whose FUN_141656710 runs UpdateWeaponAction at once, :1454-1459). The
    /// cast check reads PC::GetWeaponAction live each time (CSkillSystem::FUN_1417674a0 -> FUN_14176a8c0, skillslot.cpp:2446-2508),
    /// so the kept slot worlds (the compact tab's, the own state's poll and hold) are taken again, and the gray state is queued
    /// (FUN_1419f37f0(1)).
    /// </summary>
    void OwnHandsChanged()
    {
        playerInfo?.QueueSlotRefresh(Ms2.Ui.Hud.MainPlayerInfoController.RefreshGray);
        compactWorld = null; ownPollWorld = null; ownHoldWorld = null; slotRefreshWorld = null;
    }

    SlotWorld ownPollWorld;                         // the poll's world for the keys' skills, taken once per state
    WeaponAction ownPollHeld;

    /// <summary>The poll's world for the keys' skills (QuickSlotWorld), taken once per state. The level, hp, sp, ep and their
    /// maxima, meso, ride and the buffs' skill mask are read again each call (the auto change's CreateSkillRecord checks them,
    /// stateskill.cpp:2161-2199): SkillSlot::IsDisabled asks PCBase::GetSkillUseDisableMask (pcbase.cpp:3461-3470) at every check, so a
    /// silence that comes while no skill state runs holds the polled keys at once.</summary>
    SlotWorld OwnPollWorld()
    {
        if (ownPollWorld == null)
        {
            ownPollWorld = QuickSlotWorld();
            ownPollHeld = ownPollWorld.Weapon is { } h ? weaponActions.FindAction(h.Right, h.Left) : null;
        }
        else
        {
            // the cast check (FUN_14176a380) reads the pc's stats and ride at each call, as the hold check's world does
            var p = hudModel.Player;
            ownPollWorld.Level = p.Level; ownPollWorld.Hp = p.HpCur; ownPollWorld.Sp = p.SpCur; ownPollWorld.Ep = p.EpCur;
            ownPollWorld.MaxHp = p.HpMax; ownPollWorld.MaxSp = p.SpMax; ownPollWorld.MaxEp = p.EpMax;
            ownPollWorld.Meso = p.Mesos;
            ownPollWorld.BuffSkillMask = ownBuffs?.SkillUseDisableMask ?? 0;
            SetSlotWorldRide(ownPollWorld);
            SlotWorldLive(ownPollWorld, Net.LiveSession.Instance);
        }
        return ownPollWorld;
    }

    /// <summary>
    /// MyPC::FUN_141526730 @0x141526730 (mypc.cpp:1767-1859) with bAuto over the bound keys (CKeyTable::GetBoundKeys): the
    /// key <see cref="HeldKeyPoll.Pick"/> takes, 0 for none. The pressed keys come as events (<see cref="CastKeys"/>), so the
    /// poll reads only the keys down; <paramref name="pressed"/> is true in a frame a press went its way. 0 B.
    /// </summary>
    int PollOwnKey(out bool pressed)
    {
        pressed = framePressFrame == Engine.GetProcessFrames();
        if (hudModel?.Keys is not { } keys || Ms2.Ui.InputBlock.OwnKeysBlocked) return 0;   // the keys read nothing then (OwnKeyDown)
        keys.GetBoundKeys(boundKeys, hudModel.ServerKeys);
        castKeyWorld = OwnPollWorld();
        castKeyHeld = ownPollHeld;
        pollKeyDown ??= CastKeyDown;
        pollNoPress ??= _ => false;
        pollKeySkill ??= OwnKeySkill;
        pollAutoKeySkill ??= OwnAutoKeySkill;
        pollShortKey ??= k => hudModel?.Keys?.IsShortKey(k) == true;   // CKeyTable::IsShortKey (mypc.cpp:1779/1799/1819)
        return heldKeys.Pick(boundKeys, true, pollKeyDown, pollNoPress, pollKeySkill, true, (uint)Time.GetTicksMsec(), pollShortKey,
            pollAutoKeySkill);
    }

    /// <summary>GetSkillIdByKey and the skill table's row (FUN_141526730 :1803-1806), null for none.</summary>
    SkillData OwnKeySkill(int dik)
    {
        int id = OwnKeySkillId(dik);
        return id == 0 ? null : ownPollWorld.Tables.GetSkillData((uint)id);
    }

    /// <summary>The auto loop's row (FUN_141526730 :1820-1829): <see cref="SkillCast.AutoPickSkill"/> of the key's skill.</summary>
    SkillData OwnAutoKeySkill(int dik)
    {
        int id = OwnKeySkillId(dik);
        return id == 0 ? null : SkillCast.AutoPickSkill(ownPollWorld, id);
    }

    int OwnKeySkillId(int dik)
    {
        if (hudModel?.Keys is not { } keys || ownPollWorld == null) return 0;
        castKeyWorld = ownPollWorld;
        castKeyHeld = ownPollHeld;
        return keys.GetSkillIdByKey(dik, ownPollWorld.HasPc, CastAttackSkill, CastHeldItemSkill, hudModel.ServerKeys, null, false);
    }

    /// <summary>
    /// StateSkill::FUN_1417ef4a0 @0x1417ef4a0 (stateskill.cpp:3091-3184): the next cast goes through MyPC::vfunc_102
    /// (<see cref="UseOwnRecord"/>) once <see cref="SkillFollow.ChainsNow"/> lets it and the auto change does not veto it
    /// (<see cref="SkillCast.AutoChangeVetoes"/>); m_spNext is cleared then (:3181).
    /// </summary>
    void TryChainOwn(CastRecord running)
    {
        if (ownNext == null || player == null) return;
        if (!SkillFollow.ChainsNow(running, ownNext.Skill, ownChainType, ownWindow, hudModel.IsFeatureEnabled(0xca), ownLoop.Loop)) return;
        if (SkillCast.AutoChangeVetoes(OwnPollWorld(), running, ownNext, ownWindow)) return;   // :3150-3163
        var r = ownNext;
        ownNext = null;
        AimOwn(r, false);                          // :3170 vfunc_100(m_spNext, 0)
        r.HasSequence = r.Level.HasSequenceName;   // :3172-3174, m_bAD from its level
        if (r.HasSequence && running != null) running.MotionDone = true;   // :3177-3178 FUN_141759fc0
        ownCastingBar.Stop(OwnCastingBar, true);   // :3179 StopCastingBar(true): the bar set full
        UseOwnRecord(player, r);
    }

    /// <summary>
    /// The own sequence reached its end (<see cref="Player.SkillSequenceEnding"/>, before any movement frame): the text keys
    /// left up to the end, EndOfSequence @0x1417e9130 (stateskill.cpp:1062-1070: m_b48, m_b49, m_b112, m_b116, m_bLoop,
    /// m_nAttack 0, m_fStartTime),
    /// then FUN_1417ee120's end step (<see cref="OwnEndStep"/>) while still in the skill state. True when the state goes on.
    /// While charging or with a repeat left (<see cref="SkillLoop.HoldsEnd"/>: a loopCount motion without loopstart / loopend
    /// keys) EndOfSequence returns before any of that (:1056-1060), so m_b48 stays clear and FUN_1417ee120 only chains
    /// (FUN_1417ef4a0) and returns before its 5 s end (0x1417ee162 jumps past the test at 0x1417eeaa6): the body holds the
    /// last frame and the state stays until a chain, the charge release (<see cref="SeekOwnRelease"/>), a hit, death or a
    /// cancel.
    /// </summary>
    bool OwnSequenceEnding()
    {
        if (ownCast == null || ownEnded || player == null || (object)player.SkillSequence != ownSequence) return false;
        if (!OwnKeys(Math.Max(ownKeyPos, ownSequenceLength))) return ownCast != null;
        if (!ownLoop.HoldsEnd && OwnShotSteered())
        {
            // SetTargetAnimation(sequence, m_fSpeed, true): the same sequence from its start, its keys and attacks again
            player.HoldSkillSequence();
            player.SeekSkillSequence(0, false);
            ownKeyPos = Ms2.Net.Replay.SkillMotion.KeysFromStart;
            return true;
        }
        if (!ownLoop.EndOfSequence()) { player.HoldSkillSequence(); return true; }   // EndOfSequence :1056-1060
        ownWindow.EndOfSequence();
        ownAttack = 0;   // :1067
        ownEnded = true;
        ownEndMs = Time.GetTicksMsec();
        if (OwnEndStep()) return true;
        EndOwnStateBack();
        return false;
    }

    /// <summary>
    /// The global client's StateSkill::EndOfSequence (@gms 0x140c7db50): a magic control skill's cast (state 0x3c) plays its
    /// sequence again at the end instead of ending. That client leaves the state only by another state; here the cast also ends
    /// at a sequence's end once its guide has left the slot, since no shot of the cast is steered then.
    /// </summary>
    bool OwnShotSteered() => ownCast.Skill is { IsGms2Row: true, MagicControlEnable: not 0 }
        && Net.LiveSession.Instance?.MagicGuides?.OwnCurrent() is { } g && g.TagId == ownCast.CastId;

    /// <summary>
    /// FUN_1417ee120 @0x1417ee120 (stateskill.cpp:2893-2928) after the end, at the end and each frame after while the state
    /// holds on: in the last motion the next cast (m_spNext), else the key polled then (vfunc_104(1, 1, 1): this frame's
    /// press, else <see cref="PollOwnKey"/>), goes through vfunc_102 (<see cref="UseOwnRecord"/>) with the running state's
    /// elapsed time, unless <see cref="SkillFollow.CastsAtEnd"/> sends it to idle; m_spNext is cleared. A queued cooling cast
    /// keeps the state (the body holds the last frame), so the next step polls again; a motion without a sequence enters the
    /// state with nothing to end it (<see cref="EnterOwnSkillStateWithoutSequence"/>). False =
    /// idle (FUN_1417f0070).
    /// A record not in its last motion casts its next motion instead (<see cref="OwnNextMotion"/>).
    /// With nothing to cast the auto change FUN_1417f0570(2) goes when <see cref="SkillFollow.AutoCastsAtEnd"/> (:2905-2915).
    /// </summary>
    bool OwnEndStep()
    {
        ownEndStepFrame.Take(Engine.GetProcessFrames());
        var running = ownCast;
        if (running == null) { ownNext = null; return false; }
        running.MotionDone = true;                 // :2895 FUN_141759fc0
        if (!SkillFollow.IsLastMotion(running)) return OwnNextMotion(running);
        var next = ownNext ?? (running.Attached ? HoldAttackNext(running) : OwnEndPoll());   // :2906-2909
        ownNext = null;
        if (next == null && OwnAutoChange(2) is { } auto && SkillFollow.AutoCastsAtEnd(running, auto)) next = auto;
        if (next == null) return false;
        if (next == ownQueued) { player.HoldSkillSequence(); return true; }   // the same cooling press again: still queued
        if (!SkillFollow.CastsAtEnd(running, next.Skill)) return false;
        AimOwn(next, false);                       // :2939 vfunc_100(m_spNext, 0)
        next.HasSequence = next.Level.HasSequenceName;
        if (!UseOwnRecord(player, next)) return false;
        if (ownCast == running) player.HoldSkillSequence();
        return true;
    }

    /// <summary>
    /// FUN_1417ee120 (stateskill.cpp:2965-2980) for a record not in its last motion: the next motion's record
    /// (<see cref="SkillCast.NextMotion"/>, from where the player is now) through vfunc_102 (<see cref="UseOwnRecord"/>),
    /// idle (FUN_1417f0070) when that fails. m_spNext is left as it is; the next motion's state enter clears it.
    /// </summary>
    bool OwnNextMotion(CastRecord running)
    {
        var g = player.GlobalPosition;
        var next = SkillCast.NextMotion(running, new System.Numerics.Vector3(g.X, -g.Z, g.Y), Net.LiveSession.CastTick());
        if (next == null) return true;             // Init failed: return before the idle and the timeout (:2973)
        if (!UseOwnRecord(player, next)) return false;
        if (ownCast == running) player.HoldSkillSequence();
        return true;
    }

    /// <summary>PCBase::vfunc_100 (pcbase.cpp:2561) on the press and on a next cast in the skill state: <see cref="SkillCast.Aim"/>
    /// from where the player is now and the move keys held now (<see cref="Player.CastAimDirection"/>), else the facing now, not
    /// where it was at the press (a continue skill again keeps the running record's aim), then
    /// the auto target (<see cref="AutoTargetOwn"/>); <paramref name="turn"/> is vfunc_100's n.</summary>
    void AimOwn(CastRecord r, bool turn)
    {
        var g = player.GlobalPosition;
        var k = player.CastAimDirection(TouchAimOf(r));   // the move keys held now (FUN_141683900), godot axes; or the finger's drag
        SkillCast.Aim(r, new System.Numerics.Vector3(g.X, -g.Z, g.Y), player.FacingRotZ, new System.Numerics.Vector3(k.X, -k.Z, 0),
            ownCast, hudModel.IsFeatureEnabled(0xca), ownBuffs?.FixedZRotation ?? 0f);
        if (SkillCast.AutoTargetRuns(Net.LiveSession.Instance?.CameraModeId ?? 0)) AutoTargetOwn(r, turn);
    }

    Func<int, bool> ownKeyItemPresent;
    Func<int, int> castSlotItemId, castKeyItemId, ownItemCount;

    /// <summary>The held key's quick slot item is in the bag (<see cref="SkillCast.KeyItemHeld"/>): Unk_Inventory::HasItemCount of
    /// the slot's own item id (CKeyTable::GetQuickSlotItemIdByKey, keytable.cpp:1562) in <see cref="Net.LiveSession.Items"/>, any
    /// rarity. A key the quick slots do not hold gives false. The delegates are made once.</summary>
    bool OwnKeyItemPresent(int key)
    {
        if (Net.LiveSession.Instance == null) return true;
        castSlotItemId ??= i => playerInfo?.ShownEntry(i).ItemId ?? 0;
        castKeyItemId ??= k => hudModel?.Keys?.GetQuickSlotItemIdByKey(k, playerInfo != null ? castSlotItemId : null) ?? 0;
        ownItemCount ??= id => Net.LiveSession.Instance?.ItemCount(id, 0) ?? 0;
        return SkillCast.KeyItemHeld(key, castKeyItemId, ownItemCount);
    }

    Action<CastRecord> ownAutoTarget;

    /// <summary>
    /// PCBase::vfunc_101 (pcbase.cpp:2598-2599) for the own player: <see cref="SkillCast.AutoTarget"/> over the live
    /// candidates and the owner (<see cref="FillHitObjects"/>); with <paramref name="turn"/> (vfunc_100's n) a pick sets the
    /// player's target yaw (SetTargetYaw, :2684-2685; PCBase::SetTargetYaw @pcbase.cpp:1431), which the player turns to over
    /// the next frames (<see cref="Player.TurnTo"/>); the loop end snaps to the record's rotation (<see cref="OwnLoopEnd"/>).
    /// </summary>
    void AutoTargetOwn(CastRecord r, bool turn)
    {
        if (r?.Skill == null || r.Skill.AutoTargeting == 0) return;
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
        var pos = FillHitObjects(me);
        if (!SkillCast.AutoTarget(r, pos, me.FacingRotZ, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hitObjects),
                hitQueried, hitIds, (slotField?.PkMode ?? 0) != 0, out float yaw) || !turn) return;
        float rad = Mathf.DegToRad(yaw);   // MS2 forward (sin z, -cos z) is godot (sin z, 0, cos z)
        me.TurnTo(new Vector3(Mathf.Sin(rad), 0, Mathf.Cos(rad)));
    }

    /// <summary>The objects an own area pick tests: the live candidates and the owner last; the owner's MS2 position.</summary>
    System.Numerics.Vector3 FillHitObjects(Player me)
    {
        var live = Net.LiveSession.Instance;
        live?.HitCandidates(hitObjects);
        if (live == null) hitObjects.Clear();
        var g = me.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        var own = OwnPcRelation(live);
        own.Position = pos; own.Body = me.HitBody(pos); own.IsOwner = true; own.Hp = 1;
        own.Lift = me.SequenceLift; own.Riding = me.Riding; own.RideeHeight = me.Mount?.Data?.Height ?? 0f;   // vfunc_26 is the ridee's box (DamageHitEffects.Extent)
        // PCBase::FUN_141678710: the ground point under the player, zero with no ground below
        own.Ground = me.GroundDistance == float.MaxValue ? default : pos - new System.Numerics.Vector3(0, 0, me.GroundDistance);
        own.Hidden = ownBuffs?.IsHidden ?? false;
        own.StateId = live?.OwnCurStateId(OwnSkillStateRuns()) ?? 0; own.Invincible = ownBuffs?.Invincible ?? 0;
        hitObjects.Add(own);
        return pos;
    }

    /// <summary>The own PC's side of PC::vfunc_122 and its forceApplyTarget: its id, a pc of its PvP team with its HasPvPPoint
    /// (<see cref="Net.LiveSession.OwnPvp"/>), its party id
    /// (PC::FUN_141661bc0), its guild name (PC::GetGuildName, <see cref="Ms2.Net.Packets.MyCharacter.GuildName"/>: the range
    /// filter's owner side) and its buff list's pvp on/off and forceApplyTarget bits.</summary>
    HitCandidate OwnPcRelation(Net.LiveSession live) => new()
    {
        Id = live?.SelfObjectId ?? 0, Kind = HitKind.Pc, Team = live?.OwnPcTeam ?? 1, PvPPoint = live?.OwnPvp.HasPoint ?? false,
        PartyId = live?.Party?.PartyId ?? 0, GuildName = live?.Me.GuildName, Survival = live?.GlobalSurvivalKind ?? 0,
        PvpOnOff = ownBuffs?.IsPvpOnOff ?? false, ForceApplyTarget = ownBuffs?.ForceApplyTarget ?? 0,
    };

    /// <summary>vfunc_104(1, 1, 1) at the end step: this frame's press, else the key held (<see cref="PollOwnKey"/>); the queued
    /// cooling record for its own key and skill, but not a continue round queued at the loopend (a new record replaces it);
    /// null for none or a key still refused (<see cref="HeldAsk"/>).</summary>
    CastRecord OwnEndPoll()
    {
        if (framePressFrame != Engine.GetProcessFrames())
        {
            var cr = CompactPress(ownWindow, out bool picked);   // mypc.cpp:1682: the compact pick first
            if (picked) return cr;
        }
        int dik = PollOwnKey(out bool pressed);
        if (pressed) return framePress;
        if (dik == 0) return null;
        var s = OwnKeySkill(dik);
        if (s == null) return null;
        // a continue round queued at the loopend (Charged) is not the key's cast: MyPC::vfunc_104 (mypc.cpp:1668-1729) builds a
        // new record each call and vfunc_102 queues it in the round's place (SetChargeRecord, :1152-1166)
        var o = PeekKey(dik);
        if (ownQueued != null && ownQueued.Key == dik && !ownQueued.Charged && ownAsk.Keeps(ownQueued, o)) return ownQueued;
        if (ownAsk.IsRefused(dik, s, ownCast, ownWindow, o)) return null;
        KeyRequest(dik, out var r);
        if (r == null) ownAsk.Refuse(dik, s, ownCast, ownWindow, o, true);
        else ownAsk.Queue(r, o);
        return r;
    }

    /// <summary>Each frame after the end while the state holds on: 5 s after EndOfSequence (stateskill.cpp:2985-2991) or a step
    /// with nothing to cast goes to idle. Not in the frame the sequence ended: <see cref="OwnSequenceEnding"/> ran its step.</summary>
    void TickOwnEnded()
    {
        if (!player.SkillSequenceHeld) { EndOwnState(); return; }
        if (OwnSwingCancel()) return;
        if (!ownEndStepFrame.Take(Engine.GetProcessFrames())) return;   // the sequence's end ran this frame's step
        var running = ownCast;
        if (Time.GetTicksMsec() - ownEndMs > 5000 || (!OwnEndStep() && ownCast == running)) { player.CancelSkillSequence(); EndOwnStateBack(); }
    }

    /// <summary>
    /// StateSkill::FUN_1417f0070 (@0x1417f0070, stateskill.cpp:2811-2822), the skill state's end to the next state: a record
    /// attached to an actor goes back to StateHold on its actor and node (vfunc_59(0x20) with StateHoldData{m_nB0, m_strB8}),
    /// any other to idle. The skill state's exit runs first (<see cref="EndOwnState"/>, vfunc_5).
    /// </summary>
    void EndOwnStateBack()
    {
        bool hold = HoldAttack.BackToHold(ownCast, out int id, out string node);
        EndOwnState();
        if (hold) player?.HoldOn(id, node);
    }

    /// <summary>
    /// StateHold::FUN_1417cce10 (@0x1417cce10, stateholddata.cpp:417-446), the last step of StateHold::vfunc_8 for the attack
    /// key's press: the hold's own vfunc_8 ran State::vfunc_8's key poll first (StateMoveSkill::vfunc_8 mode 1), so a key that
    /// cast from the hold already went (<see cref="CastKeys"/>), and this reads the hold the press came in
    /// (<paramref name="holdId"/>, <paramref name="holdNode"/>). With <see cref="HoldAttack.StartAllowed"/> the Constants
    /// HoldAttackSkillID level 1 record (Unk_InventorySkillRequest, CreateSkillRecord) attached to the held actor and node goes
    /// to MyPC::vfunc_102 (<see cref="UseOwnRecord"/>). True when it went.
    /// </summary>
    bool HoldAttackPress(InputEvent e, int holdId, string holdNode)
    {
        if (holdId == 0 || player == null || hudModel?.Keys == null || Ms2.Ui.InputBlock.OwnKeysBlocked) return false;
        if (e is not InputEventKey { Pressed: true, Echo: false } k || !IsActionKeyEvent(k, AttackAction)) return false;
        var live = Net.LiveSession.Instance;
        var t = player.HoldLookup?.Invoke(holdId, holdNode) ?? default;
        if (!HoldAttack.StartAllowed(hudModel.IsFeatureEnabled(HoldAttack.Feature), true, live?.Me.User?.JobCode ?? 0,
                t.Kind != Ms2.Net.Replay.HoldKind.None, live?.OwnPcTeam ?? 1, t.Team, t.Kind == Ms2.Net.Replay.HoldKind.Npc))
            return false;
        return HoldAttackRecord(holdId, holdNode) is { } r && UseOwnRecord(player, r);
    }

    /// <summary>
    /// StateMoveSkill::vfunc_8 (@0x1417df2d0, statemanager.cpp:696-716) in mode 1, the glide's: vfunc_37 (@0x1417df4e0, :756-764)
    /// with no text field focused asks CKeyTable::IsSkillKeyPressed of the glide's skill (<see cref="Ms2.Ui.KeyTable.IsSkillKey"/>),
    /// and a press leaves for the fallback state (FUN_1417df370) before State::vfunc_8's key poll, so the key casts nothing
    /// that frame. True when the press ended the glide.
    /// </summary>
    bool GlideKeyExit(InputEvent e)
    {
        if (player is not { IsGliding: true } p || Ms2.Ui.InputBlock.OwnKeysBlocked || hudModel?.Keys is not { } keys) return false;
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return false;
        var slots = hudModel.ServerKeys;
        int skill = p.GlideSkill;
        for (int dik = 1; dik < KeyIdEnd; dik++)
            if (EventIsKey(k, dik) && keys.IsSkillKey(dik, skill, slots)) return p.GlideFallback();
        return false;
    }

    bool IsActionKeyEvent(InputEventKey k, int action)
    {
        foreach (int dik in hudModel.Keys.KeysOfAction(action))
            if (EventIsKey(k, dik)) return true;
        return false;
    }

    /// <summary>The hold attack's record (stateholddata.cpp:434-442, stateskill.cpp:2146-2154): Constants HoldAttackSkillID at
    /// level 1 with its row's sequence flag, attached to the actor and node (m_nB0 / m_strB8); null when the skill has no
    /// level 1 or the record is refused.</summary>
    CastRecord HoldAttackRecord(int targetId, string node)
    {
        uint id = (uint)hudModel.Tables.HoldAttackSkillId;
        var w = QuickSlotWorld();
        if (w.Tables.Skills.GetSkillLevelData(id, 1) is not { } row) return null;
        var req = OwnCastRequest(player, w.WeaponSkill(id), 1, 0);   // @gms 0x140463cb0 (stateholddata.cpp:559, stateskill.cpp:2750)
        req.HasSequence = row.HasSequenceName;
        FillCastWorld(w, player, false);
        return HoldAttack.Attach(SkillCast.CreateRecord(w, castWorld, req).Record, targetId, node);
    }

    /// <summary>StateSkill::FUN_1417f0230 (@0x1417f0230, stateskill.cpp:2129-2156) for a running record attached to an actor:
    /// with <see cref="HoldAttack.ChainAllowed"/> (the attack key held) the next hold attack record on the same actor and node,
    /// else null.</summary>
    CastRecord HoldAttackNext(CastRecord running)
    {
        if (running == null || player == null || !HoldAttackChainOpen(running)) return null;
        return HoldAttackRecord(running.AttachId, running.AttachNode);
    }

    /// <summary>
    /// StateSkill::FUN_1417eeb10 (stateskill.cpp:2996-3016) with bChain for a record attached to an actor: FUN_1417f0230
    /// (<see cref="HoldAttackNext"/>) after the key poll's FUN_1417eeb10(false) (<see cref="PollOwnKeys"/>), the auto change (<see cref="OwnAutoPress"/>) without a record,
    /// then FUN_1417eed70 (<see cref="OwnPress"/>). The client makes a record each frame the key is held; here a queued hold
    /// attack is not made again, and one refused (or not made) is asked again when the state, the window or what its request
    /// comes to (<see cref="HeldAsk.PeekRecord"/>) changes, so a held key costs 0 B/frame while nothing does.
    /// <paramref name="chainOpen"/> is <see cref="HoldAttackChainOpen"/> this frame.
    /// </summary>
    void PollHoldAttack(CastRecord running, bool chainOpen)
    {
        if (ownNext is { Attached: true }) return;
        var w = OwnPressWindow();
        if (!chainOpen) { OwnAutoPress(); return; }
        var o = PeekHoldAttack();
        if (holdAsk.IsRefused(0, null, running, w, o)) { if (holdAsk.NoRecord) OwnAutoPress(); return; }
        var r = HoldAttackRecord(running.AttachId, running.AttachNode);
        if (r == null) { holdAsk.Refuse(0, null, running, w, o, true); OwnAutoPress(); return; }
        if (!OwnPress(r, false)) holdAsk.Refuse(0, null, running, w, o, false);
    }

    readonly HeldAsk holdAsk = new();               // the hold attack's last request (FUN_1417f0230)

    /// <summary>What <see cref="HoldAttackRecord"/> comes to now, without the record. 0 B.</summary>
    SkillCast.Outcome PeekHoldAttack()
    {
        var w = OwnPollWorld();
        if (w.Tables.Skills.GetSkillLevelData(w.WeaponSkill((uint)hudModel.Tables.HoldAttackSkillId), 1) is not { } row) return default;
        FillCastWorld(w, player, false);
        return holdAsk.PeekRecord(w, castWorld, row);
    }

    /// <summary><see cref="HoldAttackNext"/>'s test without the record.</summary>
    bool HoldAttackChainOpen(CastRecord running)
    {
        var live = Net.LiveSession.Instance;
        var t = player.HoldLookup?.Invoke(running.AttachId, running.AttachNode) ?? default;
        return HoldAttack.ChainAllowed(hudModel.IsFeatureEnabled(HoldAttack.Feature), live?.AttackKeyHeld ?? false, live?.Me.User?.JobCode ?? 0,
            true, t.Kind != Ms2.Net.Replay.HoldKind.None, t.Kind == Ms2.Net.Replay.HoldKind.Npc);
    }

    /// <summary>The own skill state's exit to another state than a skill state (vfunc_5, stateskill.cpp:515-565): the exit
    /// (<see cref="ExitOwnSkillState"/>) and the charge tick cleared (:564-565, n != 0x10; <see cref="SkillLoop.LeaveSkillState"/>).</summary>
    void EndOwnState()
    {
        ExitOwnSkillState();
        ownLoop.LeaveSkillState();
    }

    /// <summary>StateSkill's exits vfunc_5 and vfunc_7 (stateskill.cpp:548-555, :585-589): leaving the state of the held item's
    /// skill lets the item go and sends RequestCube 0x12 (PC::SendRequestCube).</summary>
    void LeaveOwnHeldItem(CastRecord r)
    {
        if (r?.Skill != null && Net.LiveSession.Instance is { HeldItem.Held: true } live)
            live.LeaveSkillHeldItem((int)r.Skill.Id, HeldObjectSkill(live));
    }

    /// <summary>StateSkill's exits vfunc_5 and vfunc_7 (stateskill.cpp:520, :582): CMagicService::RemoveCasterModels(m_nCastId, 0, 0),
    /// the running cast's delay-0 magics that have not fired are dropped (<see cref="OwnTagMagics.CancelCaster"/>). vfunc_5
    /// (:556-561) also releases, on every exit with a record, the own magic control guide whose tag is the cast id
    /// (<see cref="Net.LiveSession.ReleaseOwnMagicGuide"/>).</summary>
    void CancelOwnMagics()
    {
        if (ownCast == null) return;
        ownTagMagics.CancelCaster(ownCast.CastId, (int)Time.GetTicksMsec());
        Net.LiveSession.Instance?.ReleaseOwnMagicGuide(ownCast.Skill, ownCast.CastId);
    }

    FrameOnce ownEndStepFrame;                     // the end step runs once a frame (StateSkill::vfunc_8)
    bool ownEnded;                                 // StateSkill m_b48: EndOfSequence came, the state holds on
    Ms2.Ui.Skills.CastStartEchoGate ownEchoGate;   // the own SkillUse echoes that insert a no-sequence cast-start effect (a mutable struct: never readonly)
    bool ownNoSequence;                            // the state's motion has no sequence: nothing played (FUN_1417f0940)
    ulong ownEndMs;                                // m_fStartTime from EndOfSequence (stateskill.cpp:1068)
    double ownSequenceLength;                      // the own sequence's kf duration
    Func<bool> ownEndingStep;

    int ownChainType;                              // StateSkill m_nChainType, 0 from the enter (stateskill.cpp:412)
    CastRecord ownNext;                            // StateSkill m_spNext: the accepted press waiting for its chain
    SkillFollow.Window ownWindow;                  // the combo flags the sequence's text keys set (m_b4a, m_b49, m_b114-m_b116)
    SkillSwingCancel ownSwing;                     // StateSkill m_ptPush / m_b110: the move and jump kept in the input window
    readonly SkillFollow.ComboKeys ownComboKeys = new();
    readonly Ms2.Net.Replay.SkillTagEffects.Keys ownTagKeys = new();   // the motion's m_mapTagEffects keys in the sequence
    readonly Ms2.Net.Replay.SkillTagEffects.Handles ownTagIds = new();  // the record's m_map138: the tag effects' ids by key
    Action<int> stopOwnTagEffect, releaseOwnTagEffect;
    Func<string, int> keepOwnEffect;
    Action<string> insertOwnEffect;
    /// <summary>The own running record's motion's effect files (the loop, loop keep, loop end and end effects the state plays,
    /// <see cref="Ms2.Net.Replay.SkillTagEffects.Handles"/>); default once its state's exit ran.</summary>
    Ms2.Net.Replay.SkillTagEffects.MotionEffects ownFx;
    /// <summary>MS2_LIVE_FX_TRACE=1: each keep, stop, release and insert of the own skill state's effects goes to the log
    /// (a live run's record of the slots; nothing is printed otherwise).</summary>
    static readonly bool OwnFxTrace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";
    /// <summary>With the trace on: each effect file the own skill state kept (the live harness's shot of it).</summary>
    internal static event Action<string> OwnEffectKept;
    Action<int> StopOwnEffect => stopOwnTagEffect ??= h =>
    {
        if (OwnFxTrace) GD.Print($"fx: own stop {h} at {Time.GetTicksMsec()}");
        Net.LiveSession.Instance?.StopKeptEffect(h);
    };
    Action<int> ReleaseOwnEffect => releaseOwnTagEffect ??= h =>
    {
        if (OwnFxTrace) GD.Print($"fx: own release {h} at {Time.GetTicksMsec()}");
        Net.LiveSession.Instance?.ReleaseStateEffect(h);
    };
    /// <summary>FUN_1411a49c0 on the player (SetActor, object kind 1: no sight test for the own PC): the kept id, 0 for none.
    /// The actor is the skill state's owner: the mount while riding (Player.CasterVisual).</summary>
    Func<string, int> KeepOwnEffect => keepOwnEffect ??= fx =>
    {
        int h = player?.CasterVisual is { } v ? Net.LiveSession.Instance?.SpawnKeptEffect(fx, v, Ms2.Audio.SoundMusicEffectState.CasterMyPc) ?? 0 : 0;
        if (OwnFxTrace) { GD.Print($"fx: own keep {fx} -> {h} at {Time.GetTicksMsec()}"); OwnEffectKept?.Invoke(fx); }
        return h;
    };
    /// <summary>InsertEffect on the player, kept by nothing: let go of at once as an insert, so no state release reaches it
    /// and its attach type 1 parts stay on the player (not <see cref="ReleaseOwnEffect"/>, which leaves them in the world).</summary>
    Action<string> InsertOwnEffect => insertOwnEffect ??= fx =>
    {
        if (OwnFxTrace) GD.Print($"fx: own insert {fx} at {Time.GetTicksMsec()}");
        Net.LiveSession.Instance?.ReleaseKeptEffect(KeepOwnEffect(fx));
    };

    /// <summary>The skill FUN_14176a8c0 compares (skillslot.cpp:3329-3336): the held item's (FUN_14053dc90) while m_n1050 is
    /// set (FUN_14165f150), else 0.</summary>
    int HeldItemSkillOf(Net.LiveSession live) => live?.HeldItem.CastSkill(HeldItemData) ?? 0;

    // the item rows the held item's skill reads, made once: the slot worlds take the held skill at each check (SlotWorldLive)
    Func<int, Ms2.Ui.Items.ItemData> HeldItemData => heldItemData ??= id => hudModel.Tables.Items.Get(id);
    Func<int, Ms2.Ui.Items.ItemData> heldItemData;

    /// <summary>The held item's skill (CItemData::FUN_14053dc90, ItemData.ObjectWeaponSkillId), 0 without one.</summary>
    int HeldObjectSkill(Net.LiveSession live) => live?.HeldItem.Skill(HeldItemData) ?? 0;

    Dictionary<int, ushort> lapenshardGrades;
    int lapenshardGradesStamp = -1;

    /// <summary>MyPC's lapenshard skill grades (m_map1740), made again when a lapenshard packet came.</summary>
    Dictionary<int, ushort> OwnLapenshardGrades(Net.LiveSession live)
    {
        if (lapenshardGrades != null && lapenshardGradesStamp == live.Lapenshards.Version) return lapenshardGrades;
        var items = hudModel.Tables.Items;
        var rows = hudModel.Tables.Lapenshards;
        lapenshardGradesStamp = live.Lapenshards.Version;
        return lapenshardGrades = live.Lapenshards.SkillGrades(id => rows.Get(id) != null, rows.Mask,
            id => items.Get(id) is { } d ? (d.SkillId, d.SkillLevel) : null);
    }

    /// <summary>MyPC::GetLapenshardSkillLevel (@0x14152fce0, mypc.cpp:4335): 0 with content 0x5b shut down or without a session,
    /// else the skill's grade. 0 B while no lapenshard packet came.</summary>
    ushort OwnLapenshardSkillLevel(uint id) =>
        Net.LiveSession.Instance is { } live && !live.ContentShutdown.IsShutdown(Ms2.Ui.Hud.LapenshardOpenGate.ShutdownContent)
        && OwnLapenshardGrades(live).TryGetValue((int)id, out var g) ? g : (ushort)0;

    // MyPC::FUN_141525580's view of the own pc, made once; its delegates read the live session and the buff list
    UseCheckWorld ownUseCheck;

    /// <summary>
    /// MyPC::FUN_141525580 @0x141525580 (mypc.cpp:2434), vfunc_102's first check (:1150): false refuses the use, and a mounted
    /// IsUnrideOnUse skill sends its ride off first (<see cref="Net.LiveSession.RideOffForSkill"/>) and is refused too.
    /// The states it refuses (0x2b, 0x2f) come from <see cref="OwnCurStateId"/>, the busy hold 0x20 from <see cref="Net.LiveSession.OwnHoldsRidee"/>. The buffs' no-fly is
    /// AdditionalCliList::FUN_140970a00 (<see cref="Ms2.Ui.Skills.AdditionalBuffList.NoFly"/>). PC::FUN_14165f150 (m_n1050) is
    /// <see cref="Ms2.Ui.HeldItem.CastFlag"/>.
    /// </summary>
    bool OwnUseAllowed(Player me, Net.LiveSession live, CastRecord r)
    {
        ownUseCheck ??= new UseCheckWorld
        {
            EmotionLearned = (id, lv) => Net.LiveSession.Instance is { } s && s.Emotions.IsLearned((int)id, lv, s.ServerTime),
            HasEnabledEffect = id => ownBuffs?.Has(id, 0, 0, 0) == true,
            ItemIdOfUid = uid => Net.LiveSession.Instance?.Inventory?.FindByUid(uid)?.Id ?? 0,
            SurvivalRefused = SurvivalItemRefused,
            SkillItemShutdown = id => Net.LiveSession.Instance?.ShutdownItems.IsSkillShutdown(id) == true,
        };
        var w = ownUseCheck;
        w.StateId = OwnCurStateId();
        w.HoldBusy = live?.OwnHoldsRidee == true;
        w.Riding = me.Mount != null;
        w.SummonedPet = live?.SummonedPetUid ?? 0;
        w.OnWater = me.OnWater;
        w.NoFly = ownBuffs?.NoFly == true;      // FUN_140970a00 (mypc.cpp:2472)
        w.ContentShutdown36 = live?.ContentShutdown.IsShutdown(0x36) == true;   // mypc.cpp:2494
        var held = live?.HeldItem;
        w.HeldFlag = held?.CastFlag == true;
        w.HasHeldItem = held is { Held: true } && held.ItemId != 0;
        w.HeldItemSkill = HeldObjectSkill(live);
        switch (SkillUseCheck.Check(r, w, out var rideOff))
        {
            case SkillUseCheck.Result.Refused:
                if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {r.Skill.Id} refused");
                return false;
            case SkillUseCheck.Result.ShutdownRefused:
                // FUN_141275260(0x2f7, 1, 1) (mypc.cpp:2496, :2508): ShowSystemNotice(text, 1, 1), the warning line and its chat line
                SystemNoticeText(Ms2.Ui.Hud.MessageBoxData.Common(SkillUseCheck.ShutdownNotice));
                return false;
            case SkillUseCheck.Result.RideOff:
                live?.RideOffForSkill(rideOff);
                GD.Print($"cast: skill {r.Skill.Id} rides off first");
                return false;
        }
        return true;
    }

    /// <summary>FindItemByUid over the global inventory (g_143ab2a90): the bag item of the uid, null when it is not there.</summary>
    Ms2.Ui.Items.Item OwnItemByUid(long uid) =>
        Net.LiveSession.Instance?.Inventory?.FindByUid(uid) is { } e ? Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) : null;

    /// <summary>CPetInventory::GetItemByUid (the summoned pet's bag): the pet bag item of the uid, null when it is not there.</summary>
    Ms2.Ui.Items.Item OwnPetItemByUid(long uid) =>
        Net.LiveSession.Instance?.Pets.Inventory?.ItemByUid(uid) is { } e ? Ms2.Ui.Hud.InventoryController.ToItem(e, hudModel.Tables.Items) : null;

    /// <summary>
    /// MyPC::vfunc_121 case 1 (mypc.cpp:3374-3390): after riding off for a skill, tries g_143ab2a90.FUN_140a62d30(skillId)
    /// (inventory.cpp:1310-1329, skill/ride/glide item with that skill), else builds the skill request with the queued
    /// remap/key flags (FUN_141764e30) and casts it (vfunc_102).
    /// </summary>
    void CastAfterRideOffSkill(Ms2.Net.Packets.RideOffUseSkill action)
    {
        if (action == null || action.Value28 == 0 || GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
        var w = QuickSlotWorld();
        if (Net.LiveSession.Instance is { } live && live.Items != null)
        {
            foreach (var bagItem in live.Items.Values)
            {
                var d = hudModel.Tables.Items.Get(bagItem.Id);
                if (d == null || d.SkillId != action.Value28) continue;
                if (d.IsConsumable || d.IsSkillItem || d.IsRideItem)
                {
                    if (UseInventoryItemSkill(me, w, bagItem.Uid, (uint)action.Value28)) return;
                }
                break;
            }
        }
        uint skillId = (uint)action.Value28;
        int level = w.Jobs?.SkillLevel(skillId) ?? 1;
        var req = OwnCastRequest(me, skillId, (ushort)level, action.Value30);
        req.HasSequence = action.Flag2C;
        FillCastWorld(w, me, false);
        if (SkillCast.CreateRecord(w, castWorld, req).Record is { } r) UseOwnRecord(me, r);
    }

    /// <summary>
    /// MyPC::vfunc_121 case 0x19 (mypc.cpp:3391-3401): after riding off for a glide/item skill, finds the item by uid
    /// (FindItemByUid) and runs g_143ab2a90.FUN_140a635f0 (inventory.cpp:1379-1400).
    /// </summary>
    void CastAfterRideOffGlide(Ms2.Net.Packets.RideOffUseGlideItem action)
    {
        if (action == null || action.Value28 == 0 || GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
        if (OwnItemByUid(action.Value28) is not { } item) return;
        var w = QuickSlotWorld();
        int skillId = QuickSlotEdit.ItemSkillId(w, item.Data);
        if (skillId <= 0) return;
        UseInventoryItemSkill(me, w, item.Uid, (uint)skillId);
    }

    /// <summary>
    /// The cast part of Unk_Inventory::FUN_140a62d30 (inventory.cpp:1318-1326): the skill's level 1 row (none: 0), a request at
    /// level 1 with that row's sequence flag and the item uid (no skill swap, no itemUse), CreateSkillRecord (its refusal
    /// notice with m_nShowError, as <see cref="RequestOwnUse"/>; 0), then MyPC::vfunc_102's result.
    /// </summary>
    bool UseInventoryItemSkill(Player me, SlotWorld w, long itemUid, uint skillId)
    {
        if (w.Tables.Skills.GetSkillLevelData(skillId, 1) is not { } row) return false;
        var req = OwnCastRequest(me, skillId, 1, 0);
        req.HasSequence = row.HasSequenceName;
        req.ItemUid = itemUid;
        FillCastWorld(w, me, false);
        var res = SkillCast.CreateRecord(w, castWorld, req);
        if (res.Record is { } r) return UseOwnRecord(me, r);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: item skill {skillId} refused, reason {res.Why}");
        if (SkillCast.ShowsRefusal(castWorld, res.Why)) ShowCastRefusal(res.Why);
        return false;
    }

    /// <summary>
    /// UIMessageBox::HandleUseBindItemSkillButton's yes (uimessagebox.cpp:1836-1865): the item (none: 0), the skill's level 1 row
    /// (none: 0), CreateSkillRecord of a request for it at level 1 with the sequence flag of that row and the item uid (no
    /// skill swap), its bind check switched off (m_bItemSkill shares +0xac with m_bNoBindCheck), then MyPC::vfunc_102.
    /// The item is looked up in the bag only (g_143ab2a90.FindItemByUid, uimessagebox.cpp:1846-1848), not the pet bag that
    /// vfunc_102's check also reads with m_bStorageItem (mypc.cpp:1172-1174), and the request has no itemUse: a pet bag
    /// item's box yes does nothing in the client either.
    /// </summary>
    bool UseBindItemSkill(long uid, uint skillId)
    {
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return false;
        if (OwnItemByUid(uid) is not { } item) return false;   // the bag only (uimessagebox.cpp:1846)
        var w = QuickSlotWorld();
        if (w.Tables.Skills.GetSkillLevelData(skillId, 1) is not { } row) return false;
        var req = OwnCastRequest(me, skillId, 1, 0);
        req.HasSequence = row.HasSequenceName;
        req.ItemUid = item.Uid;
        FillCastWorld(w, me, false);
        if (SkillCast.CreateRecord(w, castWorld, req).Record is not { } r) return false;
        r.NoBindCheck = true;
        return UseOwnRecord(me, r);
    }

    Func<int, bool> ownSkillKeyHeld;   // the swim dash's key and notice hooks, made once
    Action<int> castRefusal;

    /// <summary>
    /// MyPC::vfunc_102 @0x141521fc0 (mypc.cpp:1146) from the cooldown gate on, for a new request or the press queued behind the
    /// running skill (<see cref="TickOwnQueued"/>). True when it went (cast or queued), as vfunc_102's return.
    /// </summary>
    bool UseOwnRecord(Player me, CastRecord r)
    {
        // StateUseFurniture::vfunc_8 (stateusefurnituredata.cpp:307-313): the seated cast's record and the PC take the saved
        // position (m_vPos50, vfunc_19) before vfunc_102
        if (me.FurnitureCastFrom(out var seat)) r.Position = seat;
        var g = me.GlobalPosition;
        var live = Net.LiveSession.Instance;
        if (!OwnUseAllowed(me, live, r)) return false;
        uint now = (uint)Net.LiveSession.CastTick();
        // StateTaxiCall::vfunc_8 (statetaxicalldata.cpp:302-304): no skill fires in the taxi call's phases 0x66-0x6a
        if (live != null && live.TaxiHoldsSkill) return false;
        // MyPC::vfunc_102 (mypc.cpp:1152-1166): a skill still cooling is never sent; in the skill state it becomes the state's
        // queued press (StateSkill::SetChargeRecord @0x1417ed740, stateskill.cpp:1491, a later press replacing it), else dropped.
        // The queue clears the state record's m_nAttack (mypc.cpp:1163-1165), so it is not done (RunningOwnCast) again.
        if (live != null)
        {
            var gate = SkillCast.CooldownGate(live.Cooltimes, r, OwnSkillStateRuns(), now);
            if (gate == CoolGate.Queued) { ownQueued = r; r.QueuedCharge = true; if (ownCast != null) ownCast.MotionDone = false; }
            if (gate != CoolGate.Cast)
            {
                if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {r.Skill.Id} cooling, {(gate == CoolGate.Queued ? "queued" : "refused")}");
                return gate == CoolGate.Queued;
            }
        }
        // :1168-1193: an item kind skill needs its item; an item that binds on use asks first (the yes casts it again, unchecked)
        switch (ItemSkillBind.Check(r, OwnItemByUid, OwnPetItemByUid))
        {
            case ItemSkillBind.Step.Refused: return false;
            case ItemSkillBind.Step.Ask:
                Ms2.Ui.Hud.MessageBoxQueue.Show(ItemSkillBind.Box(hudModel, ItemSkillBind.Find(r, OwnItemByUid, OwnPetItemByUid), r.Skill.Id));
                return true;
        }
        // :1197-1203: the running skill state's elapsed time (StateSkill m_nElapsed, FUN_14028d280: ms to seconds)
        float elapsed = OwnSkillStateRuns() ? (Time.GetTicksMsec() - ownStateStartMs) * 0.001f : 0f;
        // StateSkill::FUN_1417ea570: an emotion's own route (FUN_1417eaa50, which never starts the skill state), else the
        // skill state and the mode 0 send
        if (r.Skill.IsEmotion) return UseOwnEmotion(me, live, r, now);
        // stateskill.cpp:1813: on water a level with a sequence neither sends nor starts (nStarted 0, bSend 0)
        bool onWater = me.OnWater;
        bool waterHeld = SkillCast.WaterHolds(r, onWater);
        // StateSkill::UseStateSkill (stateskill.cpp:1999-2071) for a skill naming a player state: MyPC::FUN_141527650's gate
        // (:2007, its notice; *pResult is already 1, so the cooldown below still starts), then the state entered with the
        // cast's StateSkillData (vfunc_59, :2059) before the 0x21 send; it returns nStarted 0, so no first attack fires
        int kind = r.Skill.ActionKind;
        bool glideHeld = false;
        bool stateLearnt = kind == 0 || SkillCast.StateSkillLearnt(kind, EnsureSlotJobs());   // the global client's, without a notice
        bool stateRefused = kind != 0 && (!stateLearnt || !SkillCast.StateSkillAllowed(kind, OwnStateSkillGate(me, live)));
        if (stateRefused) { if (stateLearnt) ShowCastNotice(CastNotice.Of(15), 15, preGate: true); }   // ShowSystemNotice(text, 1, 1), mypc.cpp:1962
        else if (kind == SkillCast.SwimDashState)
        {
            me.SkillKeyHeld = ownSkillKeyHeld ??= OwnSkillKeyHeld;   // StateSwimDash::vfunc_36's IsSkillKeyDown
            me.SkillRefused = castRefusal ??= ShowCastRefusal;      // its vfunc_3's FUN_141769440(7)
            me.OwnSkillUse = ownSkillUse ??= id => MoveSkillCheck.OwnUse(OwnHoldWorld(), (uint)id);   // FUN_1417df6a0's FUN_141765b80
            ownHoldWorld = null;                                    // the state's own world, taken on its first check
            me.StartSwimDash((int)r.Skill.Id, r.Level.Ep, (short)r.Level.Level);
        }
        else if (kind == SkillCast.GlideState)
        {
            // stateskill.cpp:2023-2052: the item's glide id (no item: nothing, no send); the same glide again ends it (no send),
            // else vfunc_59(0x1e, StateGlideData, 0, 1) and the send
            // The GMS2 client (@gms 0x140c7f820) needs no item: the same skill again ends the glide, and the row is the skill level's
            var gw = OwnHoldWorld();
            bool gms2 = r.Skill.IsGms2Row;
            int glideId = gms2 ? (int)r.Skill.Id : CastGate.GlideItemId(gw, r.ItemUid);
            if (glideId == 0 || me.GlideToggles((int)r.Skill.Id, glideId)) glideHeld = true;
            else
            {
                WireOwnGlide(me);
                if (gms2)
                {
                    me.OwnSkillUse = ownSkillUse ??= id => MoveSkillCheck.OwnUse(OwnHoldWorld(), (uint)id);   // the GMS2 StateGlide::vfunc_3's use check
                    ownHoldWorld = null;
                }
                me.StartGlide((int)r.Skill.Id, (short)r.Level.Level, gw.Glides.Find(glideId, (int)r.Skill.Id, r.Level.Level), r.Level.Ep, gms2);   // no row: vfunc_38 fails, StateIdle
            }
        }
        else if (kind == SkillCast.ClimbState)
        {
            me.OwnSkillUse = ownSkillUse ??= id => MoveSkillCheck.OwnUse(OwnHoldWorld(), (uint)id);   // StateClimb::vfunc_3's FUN_1417df6a0
            ownHoldWorld = null;
            me.StartClimbSkill((int)r.Skill.Id, r.Level.Ep, (short)r.Level.Level);   // the gate's snap, then StateClimb TakeUp / TakeDown
        }
        bool sent = !waterHeld && !stateRefused && !glideHeld && (live?.SendCast(r, hudModel.IsFeatureEnabled(174)) ?? false);
        // FUN_1417ebc00 after the send (stateskill.cpp:2114-2119): the held item's main type 4 skill clears m_n1050
        if (sent) live.HeldItem.CastSent(r.Skill.MainType, (int)r.Skill.Id, HeldObjectSkill(live));
        SkillCast.NotifyUse(Ms2.Ui.Guide.GuideManager.Current, r.Skill.Id);
        SkillCast.Casted(castWorld, r);
        SampleAbilityRate();   // FUN_141766cc0 (skillslot.cpp:2350): DAT_143aea120, before the cooldown starts (mypc.cpp:2627)
        float delay = 0f;
        Ms2.Formats.Model.KfAnimation seq = null;
        var motion = r.Motion < r.Level.Motions.Count ? r.Level.Motions[r.Motion] : null;
        // FUN_141525ff0 (mypc.cpp:2557-2563) reads the motion data's sequence from the actor manager (FindSequenceID of
        // m_strSeq), whether or not the skill state plays it
        if (motion != null && !string.IsNullOrEmpty(motion.SequenceName) && me.Anims?.Sequence(motion.SequenceName) is { } seqKey)
            me.Anims.Kf.TryGetValue(seqKey, out seq);
        // :1209-1227 run only when FUN_1417ea570 started the cast (nStarted): never for a state skill (UseStateSkill returns 0,
        // stateskill.cpp:2071) nor when held on water (:1813)
        bool started = kind == 0 && !waterHeld;
        if (started && r.Level.HasSequenceName)
        {
            live?.OwnKept.Keep(r);   // :1214: the PC keeps the record (m_unk_8e8)
            // :1213-1216: a level with a sequence enters the skill state (vfunc_59(0x10), which also ends a taxi call in 0x65); the cooldown counts the old state's time off
            live?.TaxiSkillCast(true);
            // CStateManager::ChangeState (statemanager.cpp:291-316) runs the old state's exit (vfunc_5) before the new state's
            // enter (vfunc_4), whose SetTargetYaw / vfunc_21 / FUN_141663d00 (stateskill.cpp:442-450) turn the body and the
            // effect objects to the record's rotation: the old cast's attach-to-node parts go to the world (:516-524) where
            // they are, not turned with the new cast (Flame Wave, then a dash the other way)
            bool wasRunning = ExitOwnStateForCast(r);
            if (motion != null && !string.IsNullOrEmpty(motion.SequenceName) && me.PlaySkillSequence(motion.SequenceName, SkillCast.MotionSpeedScale(r, OwnAttackSpeed(), OwnMapType()),
                    OwnCastMove((int)r.Skill.Id, r.Level.Level, r.Motion, r.Direction, r.TargetDistance), r.Rotation.Z, r.Skill, motion.WeaponSequenceName,
                    r.AttachId, r.AttachNode, (castMotions ??= Ms2.Formats.World.SkillTable.For(assets.Packs)).Motion((int)r.Skill.Id, r.Level.Level, r.Motion)))
                StartOwnAttacks(me, r);
            else if (wasRunning && me.SkillSequence != null)
                EnterOwnSkillStateWithoutSequence(me, r);
            delay = elapsed;
        }
        else if (started)
        {
            // mypc.cpp:1221-1226: pRidee->FUN_141706650(true) when mounted, else MyPC::FUN_141524a80(true), before FireFirstAttack
            me.ForceSyncStep();
            if (SkillAttackFire.FirstAttack(r) is int first and >= 0) FireOwnAttack(me, r, first);   // :1225 FireFirstAttack
        }
        CompactUsed(r);   // :1228 FUN_141767990, whether or not it was sent
        // :1230: after the send, the cast's own cooldown (FUN_141525ff0) from the sequence's text keys
        if (sent || (stateRefused && live != null)) live.Cooltimes.StartCast(r, seq, delay, now);
        // :1232: the charge use counts only off water (PCBase::FUN_141675ed0, pcbase.cpp:4328)
        if (!onWater) live?.Cooltimes.OnRechargeSkillUsed(r.Skill, now);
        castMotions ??= Ms2.Formats.World.SkillTable.For(assets.Packs);
        // the motion effect on the player (SetActor): AnimActivated keeps it in the record once the state's sequence starts
        // (stateskill.cpp:750-761); a state entered without a sequence never gets AnimActivated, so it keeps none (FUN_1417f0940's
        // PlayAnimation of the empty name, :2206-2252). A level without a sequence has its effect inserted by PlayCastStartEffect
        // (:1829-1838) from the server's SkillUse for the cast (StartServerOwnCast), not here: a cast that sends no SkillUse (the
        // ride / pet item, a state skill) never gets it
        // (the kept one's actor is the state's owner: the mount while riding, PCBase::vfunc_59 passing the state to the ridee)
        if (r.Level.HasSequenceName && live != null && me.Visual != null && (object)ownCast == r && !ownNoSequence
            && (object)me.SkillSequence == ownSequence && ownTagIds.Motion == 0
            && castMotions.Motion((int)r.Skill.Id, r.Level.Level, r.Motion)?.MotionEffect is { Length: > 0 } fx)
            ownTagIds.Motion = live.SpawnKeptEffect(fx, me.CasterVisual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {r.Skill.Id} level {r.Level.Level} motion {r.Motion}{(waterHeld ? " held on water" : stateRefused ? " refused in state " + OwnCurStateId() : sent ? " sent" : " (offline, not sent)")}");
        return true;
    }

    /// <summary>
    /// MyPC::vfunc_102 (mypc.cpp:1205-1233) for an emotion record: StateSkill::FUN_1417eaa50 (<see cref="EmotionCast.Use"/>)
    /// enters StateEmotion on the body (<see cref="Player.EnterEmotion"/>) and sends Emote mode 2; it returns 0, so neither the
    /// skill state nor a first attack starts (:1207-1227). FUN_141766cc0's reuse record, FUN_141767990, the cast's cooldown when
    /// it was handled (*pResult, FUN_141525ff0, :1230-1231) and the charge use (:1232-1233) follow as for any cast.
    /// Main type 0xf (the couple emotion) is <see cref="UseOwnCouple"/>. NotifyUseSKill (:1206) is <see cref="SkillCast.NotifyUse"/>.
    /// </summary>
    bool UseOwnEmotion(Player me, Net.LiveSession live, CastRecord r, uint now)
    {
        if (r.Skill.MainType == EmotionCast.MainTypeCouple) return UseOwnCouple(me, live, r, now);
        var o = EmotionCast.Use(r.Skill, me.State == Player.MoveState.Jump, me.OnWater, me.ClientStateId, me.EmotionAnim);
        if (o.Enter) me.EnterEmotion(r.Skill);
        bool sent = false;
        if (o.Send != null)
        {
            if (live != null) sent = live.SendEmote(o.Send);
            else GD.Print($"cast: emotion {r.Skill.Id} \"{o.Send.Param}\" not sent (offline)");
        }
        SkillCast.NotifyUse(Ms2.Ui.Guide.GuideManager.Current, r.Skill.Id);
        SkillCast.Casted(castWorld, r);
        SampleAbilityRate();
        CompactUsed(r);
        if (o.Handled && live != null) live.Cooltimes.StartCast(r, null, 0f, now);
        if (!me.OnWater) live?.Cooltimes.OnRechargeSkillUsed(r.Skill, now);   // mypc.cpp:1232
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"cast: emotion {r.Skill.Id} \"{r.Skill.ParamStr}\" {(o.Handled ? o.Enter ? "entered" : "kept" : "refused")}{(sent ? " sent" : "")} state {me.ClientStateId}");
        return true;
    }

    /// <summary>
    /// Each frame while the own skill state runs: StateSkill::FUN_1417f11d0 @0x1417f11d0 (stateskill.cpp:1578, from vfunc_3
    /// :623): the queued press, once <see cref="SkillCast.QueuedReady"/>, takes the player's position (:1611), its m_bAD from
    /// its level's sequence (:1612) and goes through MyPC::vfunc_102 (<see cref="UseOwnRecord"/>); the state's enter and exit
    /// (the enter, vfunc_4 :416; the ctor :340) and the state's end here drop it. A record a continue round queued (m_n98,
    /// :1589-1607) plays the loop again instead: the round's sends (<see cref="SendOwnRound"/>) and the seek
    /// (<see cref="SeekOwnLoop"/>, whose body seek runs FUN_1417f1a90, the loop's move0 / move2, :1592). 0 B/frame until it goes.
    /// </summary>
    void TickOwnQueued()
    {
        if (ownQueued == null) return;
        if (!OwnSkillStateRuns()) { ownQueued = null; return; }
        var live = Net.LiveSession.Instance;
        if (live == null || !SkillCast.QueuedReady(live.Cooltimes, ownQueued, (uint)Net.LiveSession.CastTick())) return;
        var r = ownQueued;
        ownQueued = null;
        r.QueuedCharge = false;
        if (r.Charged)
        {
            SendOwnRound(live, r, (uint)Net.LiveSession.CastTick());
            SeekOwnLoop(player);
            return;
        }
        var g = player.GlobalPosition;
        r.Position = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        r.HasSequence = r.Level.HasSequenceName;
        UseOwnRecord(player, r);
    }

    /// <summary>The own skill state's exit (StateSkill::vfunc_5, stateskill.cpp:501-570), which CStateManager::ChangeState
    /// (statemanager.cpp:291-316) runs before the next state's enter: the held item (:548-555), the magics (:520), the tag
    /// effects (:516-524, stopped or released by the body's state: 0xd in a hit), the pause (:512), the casting bar (:570)
    /// and the record's Ended (:515-516). The state's record is gone after it, so a second exit does no more than the stops.
    /// A change to another skill state (0x10) keeps the charge tick (:564-565); <see cref="EndOwnState"/> clears it.</summary>
    void ExitOwnSkillState(CastRecord next = null)
    {
        LeaveOwnHeldItem(ownCast);
        CancelOwnMagics();
        EndOwnTagEffects();
        StopOwnPause();
        ownCastingBar.Stop(OwnCastingBar, false);
        if (ownCast != null && ownCast != next) ownCast.Ended = true;   // FUN_141759fe0 unless already done
        ownCast = null;
        ownNext = null;
        ownEnded = false;
        ownNoSequence = false;
    }

    /// <summary>
    /// The skill state's exit to another skill state ahead of the new cast's turn: CStateManager::ChangeState runs the old
    /// state's vfunc_5 before the new state's vfunc_4, whose SetTargetYaw / vfunc_21 / FUN_141663d00 (stateskill.cpp:442-450)
    /// turn the body and the effect objects to the new record, so the old cast's attach-to-node parts go to the world
    /// (:516-524) where they are, not turned with the new cast (Flame Wave, then a dash the other way). A record whose
    /// sequence was already cut (a hit or a cancel this frame, before <see cref="TickOwnAttacks"/> ran its exit) gets the
    /// exit to that state instead (<see cref="EndOwnState"/>): in a hit its tag effects stop (0xd) and the charge tick clears.
    /// Without a record only the stops run, as before a first cast. True when a skill state ran.
    /// </summary>
    bool ExitOwnStateForCast(CastRecord next)
    {
        Net.LiveSession.Instance?.CancelAutoInteraction();   // vfunc_59(0x10) runs StateAutoInteraction::vfunc_5
        Net.LiveSession.Instance?.CancelInteractForCast();   // vfunc_59(0x10) runs the casting state's vfunc_5
        bool running = OwnSkillStateRuns();
        if (ownCast != null && !running) EndOwnState();
        else ExitOwnSkillState(next);
        return running;
    }

    /// <summary>StateSkill::vfunc_4's enter (stateskill.cpp:395-421, 481-483) and the motion start's clears (FUN_1417f0940
    /// :2206-2225) for <paramref name="r"/>: the record, the next press and the follow fields. The callers ran the old state's
    /// exit before the body turned (<see cref="ExitOwnStateForCast"/>); a state still held here is exited first.</summary>
    void EnterOwnSkillState(CastRecord r)
    {
        if (ownCast != null) ExitOwnSkillState(r);
        ownCast = r;
        // vfunc_4 (stateskill.cpp:481-483): a releaseObjectWeapon skill lets the held item go, without a send
        Net.LiveSession.Instance?.HeldItem.EnterSkill(r.Skill.ReleaseObjectWeapon);
        ownQueued = null;                          // StateSkill::vfunc_4 (stateskill.cpp:416)
        ownChainType = 0;                          // :412
        ownNext = null;                            // the motion's start clears m_spNext (vfunc_2 :488 -> FUN_1417f0940 :2211)
        ownWindow = default;                       // m_b11c-m_b11e too (:413-415)
        ownSwing.Reset();                          // the motion's start (FUN_1417f0940 :2215-2216)
        ownAuto.Clear();
        ownNoSequence = false;
    }

    /// <summary>
    /// MyPC::vfunc_102 (mypc.cpp:1213-1216) enters StateSkill for any record whose level has a sequence name, whatever its
    /// motion's. For a motion without one (KMS 50003500's next motions, GMS2 50102201's) StateSkill::vfunc_4
    /// (stateskill.cpp:390-498) takes the record and clears the flags, and FUN_1417f0940 (:2206-2252) clears m_spNext and
    /// m_b48, then PlayAnimation of the empty name plays nothing: no AnimActivated (:742-773), no text keys, no
    /// EndOfSequence (:1054-1071). FUN_1417ee120 (:2891-2894) then runs only FUN_1417ef4a0, which returns with m_b49, m_b116,
    /// m_nChainType and m_b112 clear (:3094-3095), so neither the next motion nor the 5 s end (:2990) comes, and
    /// FUN_1417ed7f0's swing cancel needs m_b4a or m_b114. vfunc_8's key polls (:640-641) still run. The body keeps its pose
    /// in the state until a cancel (a hit, death). Here the record is the state's, the next press and the follow fields are
    /// cleared, the attack and key fields take their no-sequence values, and the old body sequence is held as the state's.
    /// STILL-OPEN: a first cast of such a motion with no skill state running (no body sequence to hold) keeps the old path.
    /// </summary>
    void EnterOwnSkillStateWithoutSequence(Player me, CastRecord r)
    {
        EnterOwnSkillState(r);
        ownNoSequence = true;
        ownComboKeys.Set(null, null);
        ownTagKeys.Set(null, null);
        ownFx = default;
        ownEnded = false;
        ownPollWorld = null;
        ownAttack = 0;
        ownStateStartMs = Time.GetTicksMsec();
        ownPointTime = -1f;
        ownLoop.Reset();
        ownLoop.StartSequence(0);
        ownLoopStartKey = ownLoopEndKey = ownChargingAttackKey = ownChargingComboKey = -1f;
        ownTicks.Enter((uint)ownStateStartMs);     // vfunc_4 :421; no AnimActivated, so no combo ticks
        ownSequence = me.SkillSequence;
        ownHoldWorld = null;
        me.HoldSkillSequence();
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {r.Skill.Id} motion {r.Motion} has no sequence: the skill state holds");
    }

    /// <summary>StateSkill's attack count at the start of the own cast's motion: attack 0, its point's text key.</summary>
    void StartOwnAttacks(Player me, CastRecord r)
    {
        EnterOwnSkillState(r);
        var motion = r.Motion < r.Level.Motions.Count ? r.Level.Motions[r.Motion] : null;
        // the state's sequence (m_pSequence): the mount's while riding (the ridee's StateSkill, Player.PlaySkillSequence)
        var seqKeys = me.SkillSequenceKeys(me.SkillSequence);
        ownComboKeys.Set(seqKeys, motion?.SelfInputCombo);
        castMotions ??= Ms2.Formats.World.SkillTable.For(assets.Packs);
        var castMotion = castMotions.Motion((int)r.Skill.Id, r.Level.Level, r.Motion);
        ownTagKeys.Set(seqKeys, castMotion?.TagEffects);
        if (OwnFxTrace)
        {
            var sb = new System.Text.StringBuilder(); var sk = new System.Text.StringBuilder();
            if (seqKeys != null) foreach (var (kt, kx) in seqKeys) sk.Append(kx).Append('@').Append(kt.ToString("0.###")).Append(',');
            for (int i = 0; i < ownTagKeys.Count; i++) sb.Append(' ').Append(ownTagKeys[i].key).Append('@').Append(ownTagKeys[i].time.ToString("0.###"));
            GD.Print($"fx: own set {r.Skill.Id} lv {r.Level.Level} motion {r.Motion} seq {me.SkillSequence} keys {seqKeys?.Count ?? -1} [{sk}] tags {castMotion?.TagEffects?.Count ?? -1} list{sb}");
        }
        ownFx = castMotion != null ? Net.RemoteLayer.EffectsOf(castMotion) : default;
        ownSequenceLength = me.SkillSequenceLength(me.SkillSequence);
        ownEnded = false;
        ownPollWorld = null;
        me.SkillSequenceEnding = ownEndingStep ??= OwnSequenceEnding;
        me.SkillKeysBeforeMove = ownKeysBeforeMove ??= OwnKeysBeforeMove;
        me.SkillLeavesForWater = ownLeavesForWater ??= OwnLeavesForWater;
        ownSync.Reset(new System.Numerics.Vector3(0, 0, me.FacingRotZ));   // vfunc_4 (:484-487): the owner's rotation
        ownAttack = 0;
        ownSequence = me.SkillSequence;
        ownStateStartMs = Time.GetTicksMsec();
        ownPointTime = OwnPointTime(me);
        // vfunc_4 (stateskill.cpp:395-420) and the sequence start (FUN_1417f0940 :2226-2238): the loop fields, the repeats
        ownLoop.Reset();
        ownLoop.StartSequence(r.Motion < r.Level.Motions.Count ? r.Level.Motions[r.Motion].LoopCount : 0);
        ownLoopStartKey = me.SkillSequenceKeyTime(ownSequence, "loopstart");
        ownLoopEndKey = me.SkillSequenceKeyTime(ownSequence, "loopend");
        ownChargingAttackKey = me.SkillSequenceKeyTime(ownSequence, "charging_attack");
        ownChargingComboKey = me.SkillSequenceKeyTime(ownSequence, "charging_combo");
        float speed = SkillCast.MotionSpeedScale(r, OwnAttackSpeed(), OwnMapType());
        ownTicks.Enter((uint)ownStateStartMs);     // :421
        ActivateOwnComboTicks(me, speed, false);
        ownKeyPos = -1;
        ownHoldWorld = null;
        SeekOwnStart(me);
        // the end of AnimActivated (:773): FUN_1417f2150 times the casting bar of a showCastingBar skill
        ownCastingBar.Activated(OwnCastingBar, r.CastId, r.Skill, ownSequence != null, (long)ownStateStartMs, speed,
            motion?.LoopCount ?? 0, ownKeyTimeFn ??= OwnKeyTime, (float)ownSequenceLength);
        if (Ms2Godot.Net.LiveSession.LiveCheck && ownCastingBar.CastDuration != 0)
            GD.Print($"cast: skill {r.Skill.Id} casting bar timed at +{ownCastingBar.CastEnd - (long)ownStateStartMs} ms for {ownCastingBar.CastDuration} ms");
    }

    /// <summary>AnimActivated (stateskill.cpp:767-769), the combo ticks (<see cref="SkillStartTicks"/>); with
    /// <paramref name="restart"/> a loop round's restart, after which m_nStartTick is now (:941, :1607).</summary>
    void ActivateOwnComboTicks(Player me, float speed, bool restart)
    {
        float combo = me.SkillSequenceKeyTime(ownSequence, "combo"), self = me.SkillSequenceKeyTime(ownSequence, "selfcombo");
        if (restart) ownTicks.Restart((uint)Time.GetTicksMsec(), combo, self, ownChargingComboKey, speed);
        else ownTicks.Activate(combo, self, ownChargingComboKey, speed);
    }

    /// <summary>The own skill state's casting bar (FUN_1417f2150, StartCastingBar, StopCastingBar); one per own pc, as
    /// StateSkill's m_nCastId lives across casts.</summary>
    readonly SkillCastingBar ownCastingBar = new();
    Func<string, float> ownKeyTimeFn;
    float OwnKeyTime(string text) => player?.SkillSequenceKeyTime(ownSequence, text) ?? -1f;
    static CastingBarController OwnCastingBar => Ms2Godot.Net.LiveSession.Instance?.CastingBar;

    /// <summary>StateSkill::vfunc_3's end (stateskill.cpp:626-628): StartCastingBar once the bar's tick has passed, with the
    /// caption FUN_14028dfa0("s_action_skill_cating_progress", the skill's name from string table 4).</summary>
    void TickOwnCastingBar()
    {
        // a tick kept past a motion that timed no bar stays due with no duration (StartCastingBar returns at once): no caption
        int duration = ownCastingBar.CastDuration;
        if (duration == 0 || !ownCastingBar.Due((long)Time.GetTicksMsec())) return;
        // StartCastingBar returns without the bar (:2487-2489) and the tick stays due: no caption built each frame then
        if (OwnCastingBar is not { } bar) return;
        string caption = Ms2.Quest.ClientFormat.Format(MessageBoxData.CommonByKey("s_action_skill_cating_progress"),
            hudModel.Tables.SkillName(ownCast.Skill.Id));
        ownCastingBar.Start(bar, ownCast.Skill, ownCast.CastId, caption, MessageBoxData.CommonByKey);
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"cast: skill {ownCast.Skill.Id} casting bar {duration} ms shown");
    }

    /// <summary>AnimActivated (stateskill.cpp:771-772): the state's sequence starts at the charge tick the last skill state
    /// left (<see cref="SkillLoop.StartOffset"/>; 0 after an exit to another state). The keys before it come in the first
    /// read (the read mark stays at the start).</summary>
    void SeekOwnStart(Player me)
    {
        if (ownLoop.ChargeTick == 0) return;
        me.SeekSkillSequence(ownLoop.StartOffset, false);
        ownKeyPos = Ms2.Net.Replay.SkillMotion.KeysFromStart;
    }

    /// <summary>The own PC's current attack speed for StateSkill::GetMotionSpeedScale (CalcPcAsiR of stat 0xd); 100, the
    /// sequence speed as is, without a live session.</summary>
    static long OwnAttackSpeed() => Ms2Godot.Net.LiveSession.Instance is { } live ? live.OwnAttackSpeed : 100;
    /// <summary>The field's map type, for the attack speed's cap (<see cref="SkillCast.MotionSpeedScale"/>).</summary>
    static int OwnMapType() => Ms2Godot.Net.LiveSession.Instance?.FieldMapType ?? 0;

    /// <summary>The own skill state (0x10) runs: the own cast's sequence still plays.</summary>
    bool OwnSkillStateRuns() => ownCast != null && player != null && (object)player.SkillSequence == ownSequence;

    double OwnPointTime(Player me)
    {
        var a = SkillAttackFire.AttackAt(ownCast, ownAttack);
        if (a == null || string.IsNullOrEmpty(a.Point)) return -1;
        return me.SkillSequenceKeyTime(ownSequence, a.Point);
    }

    /// <summary>
    /// Each frame while the own skill state runs (StateSkill::vfunc_8 @0x1417e6990): the text keys passed since the last frame
    /// (<see cref="OwnKeys"/>, thrown by the animation's update before vfunc_8), the key-down poll (<see cref="PollOwnPress"/>,
    /// FUN_1417eeb10 :638-639), then FUN_1417ee120's per-frame FUN_1417ef4a0 (:2889-2891) for an accepted press. After the sequence's end the state's
    /// end step each frame (<see cref="TickOwnEnded"/>). The hold of a key-down skill's key ends with the key let go outside
    /// the state (<see cref="HeldKeyPoll.Release"/>). 0 B/frame until a point fires or a key goes to a request.
    /// </summary>
    void TickOwnAttacks()
    {
        bool stopped = ownKeysStopped;
        ownKeysStopped = false;
        pollKeyDown ??= CastKeyDown;
        heldKeys.Release(pollKeyDown, OwnSkillStateRuns());
        ownIdleMs = (uint)Time.GetTicksMsec();
        if (ownCast == null)
        {
            // a skill state whose sequence did not play (StartServerOwnCast) left for another state: vfunc_5
            // (stateskill.cpp:564-565) clears the charge tick it kept, so a later cast from that state starts at 0
            if (ownLoop.ChargeTick != 0 && player?.SkillSequence == null) ownLoop.LeaveSkillState();
            return;
        }
        if (player == null || (object)player.SkillSequence != ownSequence) { EndOwnState(); return; }   // cancelled
        TickOwnCastingBar();
        if (ownEnded) { TickOwnEnded(); return; }
        // a state entered without a sequence (EnterOwnSkillStateWithoutSequence): vfunc_8's key polls, no keys to throw, no
        // chain (FUN_1417ef4a0's flags are clear) and no swing cancel
        if (ownNoSequence) { if (!stopped) PollOwnPress(); return; }
        double pos = player.SkillSequencePosition;
        if (pos < 0) return;
        // the client's animation service throws the frame's text keys in MyPC's update (mypc.cpp:2942-2966) before the
        // state's vfunc_8 polls the keys, so a window a key opens (inputcombo, the selfInputCombo key) sees that frame's
        // held key: the keys first, then the poll
        // the body's physics steps read the keys first (OwnKeysBeforeMove); this reads the ones a frame with no physics step
        // passed, and a read the steps stopped skips the rest of the frame as OwnKeys' false does
        if (stopped || !OwnKeys(pos)) return;
        PollOwnPress();
        if (!OwnSkillStateRuns() || ownEnded) return;
        var running = ownCast;
        if (ownNext != null) TryChainOwn(running);
        if (ownCast == running && OwnSkillStateRuns()) OwnSwingCancel();   // vfunc_8's last step (:725)
    }

    System.Action ownKeysBeforeMove;
    System.Action ownLeavesForWater;

    /// <summary>StateSkill::vfunc_3's water exit (stateskill.cpp:605-614, <see cref="Player.SkillLeavesForWater"/>) for the own
    /// cast: SendSkillMode4 of its id (<see cref="Net.LiveSession.SendSkillStop"/>), then vfunc_7(0x1b) and the state's exit
    /// (<see cref="EndOwnState"/>: the held item, the cast's magics, its tag effects with notKeepEffect, the pause, the
    /// casting bar). The held state after the sequence's end (m_b48) tests the water too.</summary>
    void OwnLeavesForWater()
    {
        if (ownCast == null || player == null || (object)player.SkillSequence != ownSequence) return;
        if (Net.LiveSession.LiveCheck) GD.Print($"cast: own {ownCast.Skill.Id} left for the swim on water, mode 4 {ownCast.CastId}");
        Net.LiveSession.Instance?.SendSkillStop(ownCast.CastId);
        EndOwnState();
    }
    bool ownKeysStopped;   // a physics step's key read stopped the state's read this frame (OwnKeys' false)
    uint ownIdleMs;        // the tick of the HUD's last idle frame (TickOwnAttacks), the one the AnimationPlayer last moved in

    /// <summary>
    /// The own cast's text keys read from the body's physics step before its skill motion moves
    /// (<see cref="Player.SkillKeysBeforeMove"/>): the client throws a frame's keys in the actor update before the state
    /// manager's update moves the body (PCBase::vfunc_53, pcbase.cpp:3730-3732; StateSkill::vfunc_3's FUN_1417edc20), so
    /// FireAttacksAtPoint fills at the position the body had before the move key's move. The HUD's frame
    /// (<see cref="TickOwnAttacks"/>) runs after Godot's physics steps, where a move key's move had already stepped (several
    /// steps in a slow frame): a rush point at its move0 key (Knight_DrillBlade_A p0 and move0 at 0.15 s) filled 160-380 ahead.
    /// </summary>
    void OwnKeysBeforeMove()
    {
        if (ownCast == null || ownEnded || ownNoSequence || player == null || (object)player.SkillSequence != ownSequence) return;
        double pos = player.SkillSequencePosition;
        if (pos >= 0 && !OwnKeys(pos)) ownKeysStopped = true;
    }

    /// <summary>
    /// StateSkill::FUN_1417ed7f0 @0x1417ed7f0 (stateskill.cpp:1505-1563), the swing cancel at the end of the own skill state's
    /// frame (<see cref="SkillSwingCancel"/>): a move held or a jump pressed in the motion's input window leaves the attack
    /// from its "combo" / "selfcombo" key or its end, with the attack key let go: SendSkillMode4
    /// (<see cref="Net.LiveSession.SendSkillStop"/>), then the walk or the jump. True when the state ended. While the PC holds a
    /// state flag (vfunc_63, :1515, <see cref="Ms2.Ui.InputBlock.OwnCanAct"/>) the step does nothing: the kept move and jump
    /// stay as they were and the state does not leave.
    /// </summary>
    bool OwnSwingCancel()
    {
        var me = player;
        var r = ownCast;
        var held = me.SwingHeld;
        var pressed = me.TakeSwingPressed();
        var i = SwingInput.Own(r, ownNext, ownQueued != null, me.SwingFalling, new System.Numerics.Vector2(held.X, held.Y),
            new System.Numerics.Vector2(pressed.X, pressed.Y), Player.CancelSwingKeyIsDown != 0, me.TakeSwingJumpPressed(),
            pollKeyDown ??= CastKeyDown);
        var exit = ownSwing.Step(ownWindow, i);
        if (exit == SwingExit.None) return false;
        Net.LiveSession.Instance?.SendSkillStop(r.CastId);
        EndOwnState();
        me.LeaveSkill(exit == SwingExit.Jump, new Vector2(ownSwing.Push.X, ownSwing.Push.Y));
        return true;
    }

    /// <summary>
    /// StateSkill::TextKeyEvent (stateskill.cpp:844-1030) for the text keys the own sequence passed since the last read up to
    /// <paramref name="pos"/> (a key after the last read time and not after <paramref name="pos"/>), in time order: "loopstart"
    /// (<see cref="SkillLoop.OnLoopStart"/>), "charging_combo" (<see cref="SkillLoop.OnChargingCombo"/>: with the cast key held
    /// m_b112 and the chain to the queued next cast, FUN_1417ef4a0 :955), the current attack's
    /// point (the charging skill's m_bLoop, <see cref="SkillLoop.OnAttackPoint"/>, then FireAttacksAtPoint,
    /// <see cref="FireOwnPoint"/>), "charging_attack" (<see cref="SkillLoop.OnChargingAttack"/>), "loopend"
    /// (<see cref="OwnLoopEnd"/>), then the combo keys (<see cref="SkillFollow.ComboKeys.Advance"/>; CanChainCombo :1725: not
    /// for m_b111, the charging skill flag :766, with m_b112 or repeats left) with the accepted press's chain at "combo" and
    /// "selfcombo" (FUN_1417ef4a0, :1004, :1027), so an attack point before the key fires (and sends) first. False when the
    /// state stopped reading on: a point ended it, a chain took over, or a loopend sought the next round.
    /// The move0-3 keys go to the body's skill motion (Player.SkillMotionMove). A key the motion's tag effects name plays its
    /// effect first (<see cref="OwnTagEffects"/>, :792-834).
    /// STILL-OPEN: a tag key at the same time as one of the keys above is taken before it here; the client takes them in the
    /// sequence's key order.
    /// </summary>
    bool OwnKeys(double pos)
    {
        double prev = ownKeyPos;
        ownKeyPos = pos;
        uint now = (uint)Time.GetTicksMsec();   // GetTickCountMs2
        // the charge ticks' GetTickCountMs2 (:951, :1003, :1024) is the frame the sequence passed the key; this reads the keys
        // up to where the AnimationPlayer moved it in the last idle frame (HudScene and the player run before it), so that
        // frame's tick: a physics step (OwnKeysBeforeMove) runs before this frame's idle pass and its process delta is still
        // the last frame's, so it takes the last idle frame's stamp; the HUD's own read is now less this frame's delta
        uint keyNow = Engine.IsInPhysicsFrame() && ownIdleMs != 0 ? ownIdleMs : now - (uint)(GetProcessDeltaTime() * 1000.0);
        bool charging = ownCast.Level.Combo.ChargingSkill;
        while (true)
        {
            double tk = SkillLoop.NextTextKey(prev, pos, ownLoopStartKey, ownChargingComboKey, ownPointTime, ownChargingAttackKey,
                ownLoopEndKey);
            double tc = ownComboKeys.Next(prev, pos);
            double tt = ownTagKeys.Next(prev, pos);
            double t = SkillLoop.FirstKey(tk, tc, tt);
            if (t < 0) return true;
            if (OwnFxTrace) GD.Print($"fx: own key {t:0.###} ({prev:0.###}..{pos:0.###}) tag {tt == t} text {tk == t} combo {tc == t} point {ownPointTime == t} inLoop {ownLoop.InLoop} loop {ownLoop.Loop}");
            if (tt == t) OwnTagEffects(t);
            if (tk == t)
            {
                if (ownLoopStartKey == t)
                {
                    if (!ownLoop.Loop) ownTagIds.LoopStart(ownFx.Loop, KeepOwnEffect, StopOwnEffect);   // :846-859
                    ownLoop.OnLoopStart(ownLoopStartKey, now);
                }
                // :946-956: with the key held, m_b112 and m_bLoop on, then FUN_1417ef4a0 for the queued next cast
                if (ownChargingComboKey == t
                    && ownLoop.OnChargingCombo(charging, CastKeyDown(ownCast.Key), keyNow, ownTicks.ChargingCombo, ref ownWindow)
                    && ownNext != null)
                {
                    var running = ownCast;
                    TryChainOwn(running);
                    if (ownCast != running) return false;   // the chained cast's state took over
                }
                while (ownPointTime == t)
                {
                    int attack = ownAttack;
                    ownLoop.OnAttackPoint(charging);
                    FireOwnPoint(player);
                    if (ownCast == null) return false;
                    if (ownPointTime == t && ownAttack == attack) break;
                }
                if (ownChargingAttackKey == t) ownLoop.OnChargingAttack(charging);
                if (ownLoopEndKey == t)
                {
                    ownTagIds.LoopEnd(StopOwnEffect);   // :867-873
                    OwnLoopEnd(player, now);
                    if (ownKeyPos != pos) return false;   // the next round's seek: the keys read on from there next frame
                }
            }
            if (tc == t)
            {
                var running = ownCast;
                bool canChain = !(running.Level.Combo.ChargingSkill && (ownWindow.Ended || ownLoop.Repeat != 0));
                if (ownComboKeys.Advance(ref ownWindow, prev, t, canChain, out var chainKey))
                {
                    // :1003, :1024: the charge tick from the key's tick, then FUN_1417ef4a0
                    ownLoop.OnComboKey(keyNow, chainKey == SkillFollow.ComboKey.SelfCombo ? ownTicks.SelfCombo : ownTicks.Combo);
                    if (ownNext != null)
                    {
                        TryChainOwn(running);
                        if (ownCast != running) return false;   // the chained cast's state took over
                    }
                }
            }
            prev = t;
        }
    }

    /// <summary>
    /// StateSkill::TextKeyEvent's tag effects (stateskill.cpp:792-834) for the own sequence's tag keys at <paramref name="t"/>:
    /// each plays its effect on the player unless <see cref="Ms2.Net.Replay.SkillTagEffects.Plays"/> says no (the loop's
    /// m_b117 and m_bLoop, the record's m_n9c), kept on the player by its key (m_map138) for the state's exit
    /// (<see cref="EndOwnTagEffects"/>). A key containing "EventSound" (no path here) plays the own PC's event voice
    /// (:834-841, <see cref="FieldAudio.PlayEventVoice"/>); a loop keep key starts or ends the loop keep effect (:1039-1045,
    /// <see cref="Ms2.Net.Replay.SkillTagEffects.Handles.StartLoopKeep"/>, <see cref="Ms2.Net.Replay.SkillTagEffects.Handles.EndLoopKeep"/>).
    /// </summary>
    void OwnTagEffects(double t)
    {
        for (int i = 0; i < ownTagKeys.Count; i++)
        {
            var (time, key, path) = ownTagKeys[i];
            if (time != t) continue;
            if (path == null && Ms2.Net.Replay.SkillTagEffects.LoopKeepKey(key) is int lk and > 0)
            {
                // :1039-1045: StartLoopEffect, or StopLoopEffect then PlayLoopEndEffect
                if (lk == 1) ownTagIds.StartLoopKeep(ownFx.LoopKeep, KeepOwnEffect);
                else ownTagIds.EndLoopKeep(ownFx.LoopEnd, StopOwnEffect, InsertOwnEffect);
                continue;
            }
            if (path == null && Ms2.Net.Replay.SkillTagEffects.IsPauseEventKey(key))
            {
                // :1046-1047: StartPause at the key's time
                if (ownPause.Start(Net.CameraShakes.Now, OwnPauseFps, out var shakeAt)) OwnPauseShake(shakeAt);
                Net.HitLatencyTrace.Row("pause", 0, 0, 0);
                SyncOwnPause();
                continue;
            }
            if (path == null)
            {
                // :834-836: the voice is played only for a PC owner (DynamicCast<PC>); riding, the state's owner is the mount
                if (player.Mount != null) continue;
                var at0 = player.GlobalPosition;
                FieldAudio.Instance?.PlayEventVoice(Ms2.Audio.EventSoundTable.TextKeyType(key), player.Gender,
                    Net.LiveSession.Instance?.Me.User?.JobCode ?? 0, true, Ms2.Audio.SoundMusicEffectState.CasterMyPc, at0, at0, Net.LiveSession.Instance?.OwnBuffList?.SoundPitch ?? 0);   // GetJobGroupId, as the guide's world reads it
                continue;
            }
            float at = player.SkillSequenceKeyTime(ownSequence, key);
            if (!Ms2.Net.Replay.SkillTagEffects.Plays(at, ownLoop.InLoop, ownCast.QueuedCharge, ownLoop.Loop, ownLoopStartKey,
                    ownLoopEndKey, ownChargingAttackKey))
            {
                if (OwnFxTrace) GD.Print($"fx: own tag {key} at {at:0.###} not played: inLoop {ownLoop.InLoop} queued {ownCast.QueuedCharge} loop {ownLoop.Loop} loopstart {ownLoopStartKey:0.###} loopend {ownLoopEndKey:0.###} charging_attack {ownChargingAttackKey:0.###}");
                continue;
            }
            int th = Net.LiveSession.Instance?.SpawnKeptEffect(path, player.CasterVisual,
                Ms2.Audio.SoundMusicEffectState.CasterMyPc) ?? 0;
            ownTagIds.Set(key, th);
            if (OwnFxTrace) { GD.Print($"fx: own tag {key} {path} -> {th} at {Time.GetTicksMsec()}"); OwnEffectKept?.Invoke(path); }
        }
    }

    /// <summary>
    /// StateSkill::vfunc_5 (stateskill.cpp:515-567) for the own cast's effects (<see cref="Ms2.Net.Replay.SkillTagEffects.Handles.End"/>):
    /// the motion, loop and tag effects stopped at once when the player is dead, stunned (AdditionalCliList::IsStunned, :517:
    /// the own list's stun, latched by the stun buff's entry of StateStun just before it ends the skill state), hit (the next
    /// state 0xd) or the skill has notKeepEffect, else released; then the motion's end effect inserted on the player and the
    /// loop keep effect stopped.
    /// </summary>
    /// <summary>The own skill state's hit pause (StateSkill m_pause, <see cref="SkillPauseEvent"/>): armed by the own hits'
    /// tag (<see cref="ArmOwnPause"/>), started by the sequence's "pauseEvent" key (<see cref="OwnTagEffects"/>), run each
    /// frame (<see cref="TickOwnPause"/>), stopped with the state's exit and each motion start (<see cref="StopOwnPause"/>).</summary>
    readonly SkillPauseEvent ownPause = new();
    int ownPauseHoldsMotion = -1;   // feature 0xca (JobChange_01), read once

    static float OwnPauseFps => (float)Engine.GetFramesPerSecond();   // StartPause's / UpdatePause's CMainSystem fps

    /// <summary>
    /// SkillTargetRecord::FUN_1417591b0 (skillrecord.cpp:143-157) as the own tag's hit callback (TagRecord.Hit): with the
    /// player in the skill state (MyPC GetCurStateId == 0x10, :150-151), StateSkill::ArmPauseFromTag (stateskill.cpp:1311-1317),
    /// which skips an arrow record (SkillLevelData::FUN_1408043f0, checked when the callback is made in
    /// <see cref="FireOwnAttack"/>), arms the pause with the tag's skill level's attack at <paramref name="point"/>
    /// (ArmPause :219-233). Riding, GetCurStateId is the PC's own manager's StateRide (0x21, pcbase.cpp:1117-1120; the cast runs
    /// in the mount's state), so a riding cast never arms one.
    /// </summary>
    void ArmOwnPause(SkillLevelData level, string point)
    {
        if (ownCast == null || player == null || player.Mount != null || OwnCurStateId() != Ms2.Ui.OwnPcState.StateSkill) return;
        if (ownPause.Arm(level, point, OwnPauseFps, out var shakeAt)) OwnPauseShake(shakeAt);
        Net.HitLatencyTrace.Row("arm", 0, 0, 0);
        SyncOwnPause();
    }

    /// <summary>The owner's "skill" pause key (<see cref="Player.SetSkillPaused"/>) and feature 0xca's motion hold
    /// (<see cref="Player.SkillPauseHoldsMotion"/>) from the pause as it is now: set where the pause starts, so the
    /// physics steps that follow in the frame hold too (the client throws the frame's keys before FUN_1417edc20 tests
    /// IsPauseRunning, pcbase.cpp:3730-3732, stateskill.cpp:2846-2848).</summary>
    void SyncOwnPause()
    {
        if (player == null) return;
        player.SetSkillPaused(ownPause.Paused);
        bool running = ownPause.IsRunning;
        if (running && ownPauseHoldsMotion < 0) ownPauseHoldsMotion = GameOptions.FeatureEnabled(0xca) ? 1 : 0;
        player.SkillPauseHoldsMotion = running && ownPauseHoldsMotion == 1;
    }

    /// <summary>StartPause's camera shake (:249-256) and gamepad rumble (:258-266): camera shake added when the field camera
    /// is set and on; gamepad rumble triggered via <see cref="Ms2Godot.Movement.PadPoll.StartSkillShakeRumble"/> when feature
    /// 0xc3, gamepad use, and GameOptions.GamePad.Vibration are enabled.</summary>
    void OwnPauseShake(double at)
    {
        if (ownPause.Attack is not { } a) return;
        Net.CameraShakes.SyncOption();
        if (Field.Active != null) Net.CameraShakes.Effects.Add(SkillPauseEvent.Shake(a.Pause, at), Net.CameraShakes.Option);
        Ms2Godot.Movement.PadPoll.StartSkillShakeRumble(a.Pause.ShakeDuration);
    }

    /// <summary>StateSkill::vfunc_3's UpdatePause (stateskill.cpp:624) and FUN_1417edc20's hold (:2846-2853): with feature
    /// 0xca the running pause also holds the skill's motion move.</summary>
    void TickOwnPause()
    {
        if (player == null) return;
        ownPause.Update(Net.CameraShakes.Now, OwnPauseFps);
        SyncOwnPause();
    }

    /// <summary>Unk_SkillPauseEvent::StopPause from the state's exit (:512) and its motion's start (:2225). AnimActivated's
    /// stop (:749) comes when the motion's sequence becomes the actor's target: here the sequence plays at once in the
    /// motion's start (<see cref="Player.PlaySkillSequence"/> before <see cref="StartOwnAttacks"/>, and in
    /// <see cref="OwnSkillSync"/>), so that stop is this one.</summary>
    void StopOwnPause()
    {
        ownPause.Stop();
        SyncOwnPause();
    }

    void EndOwnTagEffects()
    {
        var fx = ownFx;
        ownFx = default;
        if (ownTagIds.Count == 0 && string.IsNullOrEmpty(fx.End)) return;
        bool hard = player == null || Ms2.Net.Replay.SkillTagEffects.ExitStops(
            player.DeadFlag || player.State is Player.MoveState.Dead, Net.LiveSession.Instance?.OwnBuffList?.IsStunned ?? false,
            player.State is Player.MoveState.Hit ? 0xd : 0, ownCast != null && castMotions?.NotKeepEffect((int)ownCast.Skill.Id) == true);
        ownTagIds.End(hard, StopOwnEffect, ReleaseOwnEffect, player != null ? fx.End : null, InsertOwnEffect);
    }

    /// <summary>
    /// TextKeyEvent "loopend" (stateskill.cpp:869-944) for the own player: <see cref="SkillLoop.OnLoopEnd"/>; for a next round
    /// m_nAttack 0 and m_bSentCharging off, the record marked (m_n98), then a skill still cooling without a charge use (and not a
    /// charging skill) queues the running record (SetChargeRecord), else the round goes (<see cref="SendOwnRound"/>); an
    /// unqueued round plays the loop again (<see cref="SeekOwnLoop"/>).
    /// A next round first aims the record again (vfunc_100(m_spRecord, 1), :880-881: a continue skill keeps its own aim, see
    /// <see cref="SkillCast.Aim"/>, with the position now) and turns the owner to the record's rotation (SetTargetYaw /
    /// vfunc_21, :893-894).
    /// The record's loop effect (m_n88) was stopped at the key (<see cref="OwnKeys"/>).
    /// STILL-OPEN: the camera mode 10 yaw (FUN_1417f4ea0, :885-889).
    /// </summary>
    void OwnLoopEnd(Player me, uint now)
    {
        // fEventTime: the key's own time here (only its being non-zero is read, by the hold check)
        if (!ownLoop.OnLoopEnd(ownLoopEndKey, ownLoopEndKey, SkillCast.MotionSpeedScale(ownCast, OwnAttackSpeed(), OwnMapType()), now)) return;
        AimOwn(ownCast, true);
        float rad = Mathf.DegToRad(ownCast.Rotation.Z);   // MS2 forward (sin z, -cos z) is godot (sin z, 0, cos z)
        me.Face(new Vector3(Mathf.Sin(rad), 0, Mathf.Cos(rad)));
        ownAttack = 0;
        ownSync.ClearCharging();
        ownCast.Charged = true;
        if (Net.LiveSession.Instance is { } live)
        {
            uint tick = (uint)Net.LiveSession.CastTick();
            bool ready = live.Cooltimes.CanUseRechargeSkill(ownCast.Skill, tick);
            float cool = live.Cooltimes.Remain(ownCast.Skill.Id, false, tick);
            if (!ready && cool > 0f && !ownCast.Level.Combo.ChargingSkill) { ownQueued = ownCast; ownCast.QueuedCharge = true; }
            else SendOwnRound(live, ownCast, tick);
        }
        if (!ownCast.QueuedCharge) SeekOwnLoop(me);
        else ownPointTime = OwnPointTime(me);
    }

    /// <summary>
    /// A continue round's sends (loopend :921-924, FUN_1417f11d0 :1591-1595): the mode 3 (CSkillRecord::SendSkill), the round's
    /// cooldown (FUN_1417f16f0 @0x1417f16f0: a continue skill, not a charging skill's marked record; the loop's length at the
    /// state's speed less the charge tick, FUN_1417664e0 from the send tick with the combo flag) and the charge use
    /// (OnRechargeSkillUsed of the running record), with FUN_141767990's compact chain use (:926, :1594) before it.
    /// </summary>
    void SendOwnRound(Net.LiveSession live, CastRecord r, uint now)
    {
        live.SendRound(r);
        if (r.Skill.Continue && !(r.Level.Combo.ChargingSkill && r.Charged))
            live.Cooltimes.Start((uint)r.SendTick, r.Skill.Id,
                SkillLoop.RoundCooldown(ownLoopStartKey, ownLoopEndKey, ownLoop.Speed, ownLoop.ChargeTick), 0f, true, now);
        CompactUsed(r);
        live.Cooltimes.OnRechargeSkillUsed(r.Skill, now);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {r.Skill.Id} round {r.SendCount}");
    }

    /// <summary>
    /// The next round's start (loopend :930-942, FUN_1417f11d0 :1596-1607): the loop sequence again at loopstart plus the charge
    /// tick, and the PC's effect objects at their loopstart (PC::FUN_141663be0, :940, :1605). The forced restart reactivates
    /// the sequence, so the next frame reads the keys from 0 up to the new time
    /// (<see cref="Ms2.Net.Replay.SkillMotion.Restarted"/>): the loopstart key comes again then (its m_fChargeTime = 0 lets the
    /// hold check run for the next round), with the earlier combo keys and the current attack's point if it lies there.
    /// FUN_1417f1a90 (move0 / move2) runs in the body's seek (Player.SeekSkillSequence).
    /// The combo ticks: the restart's Update activates the sequence again, and AnimActivated (:767-769) counts them from the
    /// m_nStartTick of the round before (the state's enter for the second round) at the loopend's speed (m_fSpeed, :907); only
    /// then does m_nStartTick take the restart's tick (:941, :1607) for the next round's.
    /// </summary>
    void SeekOwnLoop(Player me)
    {
        ActivateOwnComboTicks(me, ownLoop.Speed, true);
        double t = ownLoop.LoopStart + ownLoop.ChargeTick * 0.001;
        me.SeekSkillSequence(t, true);
        // the PC's effect objects play the sequence again from its loopstart (PC::FUN_141663be0, :938-939, :1606)
        me.SeekEffectObjects(ownLoop.Speed);
        ownKeyPos = Ms2.Net.Replay.SkillMotion.KeysFromStart;
        ownPointTime = OwnPointTime(me);
    }

    /// <summary>
    /// Each frame while the own skill state runs: StateSkill::SendChargeState @0x1417ec2f0 (stateskill.cpp:1271, from vfunc_8
    /// :724), the mode 2 sync whenever the owner's move vector (m_pos98), the record's rotation or a flag changes
    /// (<see cref="SkillCast.SyncIfChanged"/>).
    /// Before it the continue skill's hold check (vfunc_8 :649-694, <see cref="SkillLoop.Hold"/>): a key bound to the skill's
    /// origin id held (<see cref="OwnSkillKeyHeld"/>), the loop keys, the charging skill flag (m_b111 = the skill's
    /// chargingSkill, :766) and FUN_141765a70 (<see cref="CastGate.CanCast"/>, only asked while a key is held).
    /// 0 B/frame while nothing changed and no key is held.
    /// Then the charging skill's release (:698-722, <see cref="SkillLoop.Release"/>): its cast key (the record's m_nA4,
    /// <see cref="CastKeyDown"/>) up outside m_bLoop skips the sequence to "charging_attack" (at 1/frequency, the kf's time
    /// here) and returns before the sync that frame.
    /// The record's rotation stays the cast's (m_ptRot is set once, skillrecord.cpp:189): FUN_1417edc20 (stateskill.cpp:2865-2873)
    /// moves a moveType 2/3 skill along the move keys (CalcMoveDirectionNoYaw), and only the body turns: MyPC::vfunc_53's
    /// UpdateTargetYawFromLook (mypc.cpp:2955-2956) unless StateSkill::vfunc_18 says no, a moveType 2 skill with feature 0xca
    /// (stateskill.cpp:730-738; Player.Step).
    /// </summary>
    void TickOwnSync()
    {
        if (!OwnSkillStateRuns()) return;
        if (ownLoop.HoldCheckRuns(ownCast.Skill))
        {
            // :651-660 a key of the skill down, :662-667 else the compact pick with bAny (FUN_1417674a0(1)) is the origin id
            bool held = OwnSkillKeyHeld((int)ownCast.Skill.OriginId) || CompactPick(true, true) == ownCast.Skill.OriginId, charging = ownCast.Level.Combo.ChargingSkill;
            bool castable = held && !charging && CastGate.CanCast(OwnHoldWorld(), ownCast.Skill.Id);
            ownLoop.Hold(held, ownLoopStartKey >= 0 && ownLoopEndKey >= 0, charging, castable);
        }
        // the release's own first test, before the key and length reads (:698 m_b111 && !m_bLoop); m_b111 is set only by
        // AnimActivated (:766), which a state entered without a sequence never gets, so it has no release
        if (!ownNoSequence && ownCast.Level.Combo.ChargingSkill && !ownLoop.Loop)
        {
            // FUN_141b6fe90 without the key: the sequence's length
            float chargingAttack = ownChargingAttackKey >= 0 ? ownChargingAttackKey : (float)(player.Anim?.CurrentAnimationLength ?? 0);
            if (ownLoop.Release(true, CastKeyDown(ownCast.Key), ownCast.Level.Combo.DisableChargingAttackSkipFrame, chargingAttack, out bool seek))
            {
                if (seek) SeekOwnRelease(chargingAttack);
                return;
            }
        }
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        var m = player.MoveVector;   // FUN_14123c360: m_pos98, the move vector, not the position (:1275, :1291)
        var req = SkillCast.SyncIfChanged(ownSync, ownCast, new System.Numerics.Vector3(m.X, m.Y, m.Z), ownLoop.Charging, ownLoop.Loop);
        if (req != null) live.SendSync(req);
    }

    /// <summary>
    /// The release's skip (vfunc_8 :708-714): the sequence restarted (SetTargetAnimation forced) and moved to the
    /// charging_attack key, so the next frame reads the keys from 0 up to there
    /// (<see cref="Ms2.Net.Replay.SkillMotion.Restarted"/>) and the attack whose point is the key fires.
    /// </summary>
    void SeekOwnRelease(float t)
    {
        if (OwnFxTrace) GD.Print($"fx: own release seek to {t:0.###} from {ownKeyPos:0.###}");
        player.SeekSkillSequence(t, false);
        ownKeyPos = Ms2.Net.Replay.SkillMotion.KeysFromStart;
    }

    /// <summary>IsKeyDown(m_nA4) (stateskill.cpp:701, :949): the cast's key is down (<see cref="OwnKeyDown"/>); false
    /// for 0 (a clicked slot).</summary>
    bool CastKeyDown(int dik) => dik != 0 && OwnKeyDown(dik);

    /// <summary>vfunc_8 :651-660: a key CKeyTable::FUN_14142c6c0 lists for the skill (keyboard, mouse, pad and the pad's combined
    /// keys, <see cref="KeyTable.AnyKeyOfSkillDown"/>) is down (IsKeyDown, <see cref="OwnKeyDown"/>).</summary>
    bool OwnSkillKeyHeld(int originId)
    {
        if (Ms2.Ui.InputBlock.OwnKeysBlocked || hudModel?.Keys is not { } keys) return false;
        return keys.AnyKeyOfSkillDown(originId, hudModel.ServerKeys, ownKeyDown);
    }

    static readonly Func<int, bool> ownKeyDown = OwnKeyDown;

    /// <summary>
    /// Unk_PCMove::IsKeyDown (@0x141682f80; StateSkill reads it through its Unk_SsMove view of the owner's move): the key is
    /// held, but nothing is while FUN_141683ef0 (@0x141683ef0) finds CInputKeyHandler::FUN_14116d7a0(0xf) set, a focused
    /// text field (a movie's or an engine control's) or the loading screen (<see cref="Ms2.Ui.InputBlock"/>).
    /// </summary>
    static bool OwnKeyDown(int id) => !Ms2.Ui.InputBlock.OwnKeysBlocked && KeyIdDown(id);

    /// <summary>The hold check's world: the quick slots' one, taken once per state, with the player's level, hp, sp, ep and
    /// meso (the cost check, FUN_14176a380) and the buffs' skill mask read again each call.</summary>
    /// <summary>
    /// PCBase::vfunc_103 @0x1416738c0 (pcbase.cpp:2703): the kept list's tail record unless CSkillRecord::FUN_141759e40 says
    /// it is done (<see cref="KeptCastRecords.Running"/>): the record stays after the state ends, done through its m_bEnd.
    /// With no live session there is no kept list and the state's record stands in for it.
    /// </summary>
    CastRecord RunningOwnCast() => Net.LiveSession.Instance is { } live ? live.OwnKept.Running()
        : ownCast is { } r && !r.Done() ? r : null;

    SlotWorld OwnHoldWorld()
    {
        // taken again in another field: a move state (the swim dash, a climb) can outlive the cast that took it
        int? fieldId = Net.LiveSession.Instance?.FieldId;
        if (ownHoldWorld == null || ownHoldFieldId != fieldId) { ownHoldFieldId = fieldId; return ownHoldWorld = QuickSlotWorld(); }
        var p = hudModel.Player;
        ownHoldWorld.Level = p.Level; ownHoldWorld.Hp = p.HpCur; ownHoldWorld.Sp = p.SpCur; ownHoldWorld.Ep = p.EpCur;
        ownHoldWorld.MaxHp = p.HpMax; ownHoldWorld.MaxSp = p.SpMax; ownHoldWorld.MaxEp = p.EpMax;
        ownHoldWorld.Meso = p.Mesos;
        ownHoldWorld.BuffSkillMask = ownBuffs?.SkillUseDisableMask ?? 0;   // GetSkillUseDisableMask at each check (pcbase.cpp:3461)
        SetSlotWorldRide(ownHoldWorld);
        SlotWorldLive(ownHoldWorld, Net.LiveSession.Instance);
        return ownHoldWorld;
    }

    /// <summary>
    /// StateSkill::FireAttacksAtPoint @0x1417f0f10: every attack in a row at the point fires (FUN_1417ecce0 through
    /// <see cref="SkillAttackFire.Fire"/>, the send through LiveSession.SendDamage), then the next attack's point.
    /// </summary>
    void FireOwnPoint(Player me)
    {
        if (ownCast.QueuedCharge) return;   // FireAttacksAtPoint :2276: a queued record fires nothing
        int n = SkillAttackFire.AttacksAtPoint(ownCast, ownAttack);
        for (int i = 0; i < n; i++)
        {
            FireOwnAttack(me, ownCast, ownAttack++);
            ownCastingBar.Stop(OwnCastingBar, false);   // FireCurrentAttack's StopCastingBar (stateskill.cpp:2267)
        }
        ownPointTime = OwnPointTime(me);
    }

    /// <summary>The own cast check's target of a global skill that needs one (<see cref="SkillAttackFire.HasCastTarget"/>).</summary>
    bool OwnCastHasTarget(SkillLevelData level)
    {
        if (player is not { } me || !IsInstanceValid(me)) return true;
        var pos = FillHitObjects(me);
        return SkillAttackFire.HasCastTarget(level, pos, me.FacingRotZ, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hitObjects),
            crtRand, hitQueried, hitIds, (slotField?.PkMode ?? 0) != 0);
    }

    /// <summary>The number of targets of an own attack with the own effects' cut (<see cref="SkillHit.TargetCount"/>).</summary>
    int OwnTargetLimit(SkillAttackData attack, int skillId) => attack.Gms2Row
        ? SkillHit.TargetCount(attack, (uint)skillId, Net.LiveSession.Instance?.SkillRows?.Invoke((uint)skillId)?.GroupIds ?? 0, ownBuffs)
        : attack.TargetCount;
    Func<SkillAttackData, int, int> ownTargetLimit;

    /// <summary>
    /// StateSkill::FUN_1417ecce0 @0x1417ecce0 for the own record <paramref name="r"/>'s attack <paramref name="attack"/>: the
    /// area pick and the send (<see cref="SkillAttackFire.Fire"/>, LiveSession.SendDamage), a magic model per target record
    /// started at the attack's tick (:1347), then the models run once.
    /// </summary>
    void FireOwnAttack(Player me, CastRecord r, int attack)
    {
        var live = Net.LiveSession.Instance;
        var pos = FillHitObjects(me);
        nextSerial ??= () => serialIds.Next(Net.LiveSession.Instance?.SelfObjectId ?? 0);
        var req = SkillAttackFire.Fire(r, attack, pos, me.FacingRotZ,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hitObjects), crtRand, nextSerial, hitQueried, hitIds,
            (slotField?.PkMode ?? 0) != 0, ownTargetLimit ??= OwnTargetLimit);
        if (req != null)
        {
            ownNodePosition ??= OwnNodePosition;
            ownRayCast ??= MagicRayCast;
            var at = SkillAttackFire.AttackAt(r, attack);
            // FUN_1417591b0's ArmPauseFromTag, made only for a tag whose level has a pause at the point (no arrow record)
            var lv = r.Level;
            string point = at.Point;
            Action arm = at.ArrowRecord || SkillPauseEvent.FindAttack(lv, point) == null ? null : () => ArmOwnPause(lv, point);
            ownTagMagics.Add(r.Skill, at, r, req.Targets, (int)Time.GetTicksMsec(),
                hudModel.Tables.MagicPaths, ownNodePosition, arm, new TagIdentity(r.CastId, (int)r.Skill.Id,
                    (short)(r.Level?.Level ?? 0), r.Motion, (byte)attack), live?.SelfObjectId ?? 0, pos, ownRayCast,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hitObjects));
        }
        bool sent = req != null && (live?.SendDamage(req) ?? false);
        Net.HitLatencyTrace.Row("point", r.CastId, attack, req?.Targets.Count ?? 0);
        TickOwnTagMagics();
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: skill {r.Skill.Id} attack {attack} targets {req?.Targets.Count ?? 0}{(sent ? " sent" : " (offline, not sent)")}"
            + (req?.Targets.Count is null or 0 ? NoTargetDetail(pos) : "")
            + (req == null ? "" : $" [sub0 serial/target/hit/links: {string.Join(", ", req.Targets.Select(t => $"{t.Serial}/{t.TargetId}/{t.Hit}/{t.Links.Count}"))}]"));
    }

    /// <summary>The tail of an attack line with no target: how many candidates the pick had and the nearest npc (id, distance), built
    /// only for that line.</summary>
    string NoTargetDetail(System.Numerics.Vector3 pos)
    {
        int n = 0, nearest = 0; float best = float.MaxValue;
        foreach (var h in hitObjects)
        {
            if (h.IsOwner) continue;
            n++;
            float d = System.Numerics.Vector3.Distance(h.Position, pos);
            if (h.Kind == HitKind.Npc && d < best) { best = d; nearest = h.Id; }
        }
        return nearest == 0 ? $", candidates {n}, no npc" : $", candidates {n}, nearest npc object {nearest} dist {best:0}";
    }

    readonly OwnTagMagics ownTagMagics = new();
    bool ownHitVolumeRead;
    // the client's s_random (an Unk_Random seeded by GetTickCountMs2() + rand(), questmasktable.cpp:381) for the hit sound pick
    static readonly Func<uint> hitSoundRand =
        new Ms2.Quest.QuestRandom(unchecked((int)System.Environment.TickCount64 + System.Random.Shared.Next(0x8000))).Next;
    readonly System.Collections.Generic.List<Ms2.Net.Packets.SkillHitRequest> ownHitSends = new();
    readonly System.Collections.Generic.List<Ms2.Net.Packets.SkillSplashRequest> ownSplashSends = new();
    readonly System.Collections.Generic.List<MagicEndEffect> ownEndEffects = new();
    readonly System.Collections.Generic.List<MagicHitSound> ownHitSounds = new();
    /// <summary>The cast record of each of <see cref="ownHitSends"/> ("Instant hit feedback" on; OwnTagMagics.HitTags).</summary>
    readonly System.Collections.Generic.List<Ms2.Ui.Hud.TagIdentity> ownHitTags = new();
    readonly System.Collections.Generic.List<bool> ownHitFlush = new();
    Func<string, System.Numerics.Vector3> ownNodePosition;
    MagicRayBlocked ownRayBlocked;
    MagicRayCast ownRayCast;
    // CMagic::FUN_141464d00's RayCastFromPoint mask (magicdata.cpp:1786): groups 0 and 9
    readonly RayQuery magicRay = RayQuery.CastRay(0x201);
    System.Collections.Generic.IReadOnlyList<Ms2.Formats.World.EffectDummy> ownDummies;
    int ownDummiesGender = -1;

    /// <summary>
    /// CMagic::FUN_14145de80 for the own cast's magics (<see cref="OwnTagMagics"/>): each due one's region fill over the live
    /// objects, its send (SkillDamage 1/1) and its area registration into the live session's tomb tag pass, posed from the
    /// player now. An arrow's end effects play in the field (CEffectService::InsertEffect, the object the own PC), and each
    /// fill's hit sounds (CMagic::PlayHitEffects) before its send. The lead is the time sync's latency maximum
    /// (<see cref="Ms2.Net.TimeSyncLatency.Maximum"/>). The owner is stunned while its buff list is (AdditionalCliList::IsStunned,
    /// <see cref="Ms2.Ui.Skills.AdditionalBuffList.IsStunned"/>): its fills and rays then send nothing (magicdata.cpp:1230,
    /// :1764). The owner's weapon material is the
    /// worn RH weapon's attackMaterial (<see cref="Ms2.Ui.Items.WornEquipment.WeaponMaterial"/>, kept by RefreshOwnWorn), the
    /// hit volume the client constant VolumeMyPcToNpc (CMagic +0x13a0, magicdata.cpp:1721), read once; the hit sounds are
    /// the own PC's (relation 1) heard from the player, picked with the client's s_random (<see cref="hitSoundRand"/>).
    /// </summary>
    void TickOwnTagMagics()
    {
        if (ownTagMagics.Count == 0) return;
        var live = Net.LiveSession.Instance;
        if (player == null || live == null) { ownTagMagics.Clear(); return; }
        ownTagMagics.HitEffects = live.HitEffects;
        ownTagMagics.TargetLimit ??= ownTargetLimit ??= OwnTargetLimit;
        ownTagMagics.BounceEffectShutdown ??= () => DamageHitEffects.WithoutThrottle(Net.LiveSession.Instance?.ContentShutdown.IsShutdown(0x73) == true, player?.Gms2Data == true);
        ownTagMagics.Guides = live.MagicGuides;   // FindRefObject: the field's magic guides the magic control arrows follow
        int now = (int)Time.GetTicksMsec();
        int lead = OwnTagMagics.Lead(live.GameSession?.Latency);
        if (!ownTagMagics.AnyDue(now, lead)) return;
        var pos = FillHitObjects(player);
        var owner = new MagicOwner(pos, player.FacingRotZ, true, live.Me.Dead, live.OwnBuffList?.IsStunned ?? false, Pc: true, ownWeaponMaterial);
        if (!ownHitVolumeRead)
        {
            slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs);
            ownTagMagics.HitVolume = slotConstants.Float("VolumeMyPcToNpc", 1f);
            ownHitVolumeRead = true;
        }
        ownRayBlocked ??= MagicRayBlocked;
        ownRayCast ??= MagicRayCast;
        // the path segment magics' start follows the fire node every tick (FUN_1414609e0)
        ownTagMagics.NodePosition ??= ownNodePosition ??= OwnNodePosition;
        ownHitSends.Clear();
        ownSplashSends.Clear();
        ownEndEffects.Clear();
        ownHitSounds.Clear();
        ownHitTags.Clear();
        ownHitFlush.Clear();
        ownTagMagics.HitTags = Settings.InstantHitFeedback ? ownHitTags : null;
        ownTagMagics.SendFlush = ownHitFlush;
        ownTagMagics.Tick(now, lead, owner, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hitObjects), live.OwnKept,
            live.TombTags, ownHitSends, crtRand, ownRayBlocked, (slotField?.PkMode ?? 0) != 0, ownRayCast, ownSplashSends, ownEndEffects,
            ownHitSounds);
        // PlayHitEffects runs before the fill's send (magicdata.cpp:1838, :1955)
        foreach (var hs in ownHitSounds)
            FieldAudio.Instance?.PlayHitSound(hs.Attack, hs.Defence, Ms2.Audio.SoundMusicEffectState.CasterMyPc,
                new Vector3(hs.At.X, hs.At.Z, -hs.At.Y), hs.Volume, player.GlobalPosition, hitSoundRand);
        if (ownHitSounds.Count > 0) Net.HitLatencyTrace.Row("sound", 0, 0, ownHitSounds.Count);
        for (int si = 0; si < ownHitSends.Count; si++)
        {
            var req = ownHitSends[si];
            Net.HitLatencyTrace.Row("fill", req.CastId, req.Attack, req.Targets.Count);
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: sub1 hit attack {req.Attack} serial {req.Serial} targets {req.Targets.Count} [{string.Join(", ", req.Targets.Select(t => $"{t.Id}/{t.Hit}"))}]");
            // "Instant hit feedback": the sent hit's spark, flash and shake at once (its sound played above)
            // a region fill's send: MyPC::FUN_14152e0c0 first (magicdata.cpp:1839-1845)
            if (si < ownHitFlush.Count && ownHitFlush[si]) player.FlushStateSync();
            if (live.SendHit(req) && si < ownHitTags.Count) live.PredictOwnHit(req, ownHitTags[si]);
        }
        foreach (var req in ownSplashSends)
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: sub2 splash attack {req.Attack} hit {req.Hit}");
            live.SendSplash(req);
        }
        foreach (var fx in ownEndEffects)
            live.PlayFieldEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), EffectBasis(fx), Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        ownHitSends.Clear();
        ownSplashSends.Clear();
        ownEndEffects.Clear();
        ownHitSounds.Clear();
        ownHitTags.Clear();
    }

    /// <summary>The magics of the server's own fire for the local player, a region's or a bounce's
    /// (<see cref="OwnTagMagics.AddServer"/>): they fly among the own cast's, and <see cref="TickOwnTagMagics"/> ticks them.</summary>
    void OnOwnServerMagics(Ms2.Net.Packets.SkillDamage d, SkillData skill, SkillAttackData attack)
    {
        if (player == null || !IsInstanceValid(player)) return;
        FillHitObjects(player);
        ownRayCast ??= MagicRayCast;
        int n = ownTagMagics.AddServer(d, skill, attack, (int)Time.GetTicksMsec(), hudModel.Tables.MagicPaths, ownRayCast,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hitObjects));
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"cast: server magics skill {d.SkillId} attack {d.AttackPoint} records {d.ProjectileCount}, made {n}");
    }

    /// <summary>An end effect's client rotation columns as a godot basis: client (x, y, z) is godot (x, z, -y), so the godot
    /// x, y and z columns are the client x, z and -y columns mapped the same way.</summary>
    static Basis EffectBasis(in MagicEndEffect fx)
    {
        static Vector3 G(System.Numerics.Vector3 v) => new(v.X, v.Z, -v.Y);
        return new Basis(G(fx.AxisX), G(fx.AxisZ), G(-fx.AxisY));
    }

    /// <summary>The player's vf36_GetNodePosition (MS2 coordinates): the effect dummy <paramref name="node"/>, else the player's
    /// position.</summary>
    System.Numerics.Vector3 OwnNodePosition(string node)
    {
        if (player == null) return System.Numerics.Vector3.Zero;
        var at = player.GlobalPosition;
        if (!string.IsNullOrEmpty(node))
        {
            if (ownDummiesGender != player.Gender)
            {
                ownDummies = Ms2.Formats.World.EffectDummyTable.Load(assets.Packs).Pc(player.Gender);
                ownDummiesGender = player.Gender;
            }
            at = Ms2Godot.World.DummyAnchor.Point(ownDummies, node, player.Visual?.GetNodeOrNull<Node3D>(ModelPath), player.RootName) ?? at;
        }
        return new System.Numerics.Vector3(at.X, -at.Z, at.Y);
    }
    static readonly NodePath ModelPath = "Model";

    /// <summary>CPhysXHelper::RayCastFromPoint(from, out, dir, length, 0x201) != 0, in MS2 coordinates, past the player's own body.</summary>
    bool MagicRayBlocked(System.Numerics.Vector3 from, System.Numerics.Vector3 dir, float length)
    {
        if (player == null) return false;
        var to = from + dir * length;
        var a = new Vector3(from.X, from.Z, -from.Y);
        var b = new Vector3(to.X, to.Z, -to.Y);
        return magicRay.Nearest(player.GetWorld3D().DirectSpaceState, a, b, player.GetRid(), 0x201) != null;
    }

    /// <summary>CPhysXHelper::RayCastFromPoint(from, out hit, dir, length, 0x201), in MS2 coordinates, past the player's own
    /// body: the arrow magic's start and flight rays (CMagic::FUN_1414609e0, FUN_14145ec50).</summary>
    bool MagicRayCast(System.Numerics.Vector3 from, System.Numerics.Vector3 dir, float length, out System.Numerics.Vector3 hit)
    {
        hit = default;
        if (player == null) return false;
        var to = from + dir * length;
        var a = new Vector3(from.X, from.Z, -from.Y);
        var b = new Vector3(to.X, to.Z, -to.Y);
        if (magicRay.Nearest(player.GetWorld3D().DirectSpaceState, a, b, player.GetRid(), 0x201) is not { } h) return false;
        hit = new System.Numerics.Vector3(h.Position.X, -h.Position.Z, h.Position.Y);
        return true;
    }

    Action unwatchOwnSkill;
    Func<uint, int, float> slotCooldownRemain;
    Func<uint, (float, bool)> slotCooldownTotal;
    Func<SkillData, int> slotRechargeRemain;

    /// <summary>
    /// The live session's own skill packets: the cooldowns look up the HUD's skill rows, and the own state's cancel (State::vfunc_7(1)
    /// from OnSkillCancel / OnSkillUseFailed) ends the own cast's sequence when the player is in the skill state (0x10) of the uid.
    /// Mode 6's cancel of the current state skill state (the swim dash, climb, glide or hold) goes to StateIdle
    /// (<see cref="Player.CancelRefusedState"/>); the summon state's cancel does nothing. While riding, GetCurStateId is StateRide,
    /// so no cancel of mode 5, mode 6 or OnSkillCancel matches the own state.
    /// </summary>
    void WatchOwnSkill()
    {
        unwatchOwnSkill?.Invoke();
        if (Net.LiveSession.Instance is not { } live) return;
        sinks.Own(v => live.SkillRows = v, () => live.SkillRows, (Func<uint, SkillData>)(id => hudModel?.Tables.Skills.GetSkillData(id)));
        _ = hudModel?.Tables.MagicPaths;   // read now, not in the frame of the first own attack (LoadMagicPath runs at the table load)
        Action<long, int> on = (uid, state) =>
        {
            // GetCurStateId is the PC's own manager (pcbase.cpp:1117-1120): riding it is StateRide (0x21), so neither mode 5
            // (scenestategame.cpp:3437), mode 6 (:3443) nor OnSkillCancel (:3417) cancels a state the mount runs
            if (player?.Mount != null) return;
            if (state != 0x10)
            {
                if (player?.CancelRefusedState(state) == true) GD.Print($"cast: state {state:x} refused by the server");
                return;
            }
            if (ownCast == null || player == null || (object)player.SkillSequence != ownSequence) return;
            // mode 5 and OnSkillCancel compare PCBase::vfunc_103's uid (:3436, :3415): the kept record until it is done, so a
            // cast in its last motion's end hold is not cancelled; mode 6 (uid 0 here) names the state alone
            if (uid != 0 && (RunningOwnCast() is not { } running || running.CastId != uid)) return;
            GD.Print($"cast: skill {ownCast.Skill.Id} cancelled by the server");
            player.CancelSkillSequence();
            EndOwnState();
        };
        Action<Ms2.Net.Packets.SkillSync> sync = OwnSkillSync;
        Action<Ms2.Net.Packets.SkillUse> use = OwnSkillUse;
        live.OwnStateCancelled += on;
        live.OwnSkillSync += sync;
        live.OwnSkillUse += use;
        unwatchOwnSkill = () => { live.OwnStateCancelled -= on; live.OwnSkillSync -= sync; live.OwnSkillUse -= use; };
    }

    /// <summary>
    /// OnSkillSync @0x141718150 (scenestategame.cpp:3378) for the own player: another cast than the own running one (no record,
    /// another uid or motion, or the sequence no longer playing) makes the packet's record (<see cref="SkillCast.FromServer"/>)
    /// and starts it (<see cref="StartServerOwnCast"/>).
    /// The running cast's update (:3395-3402): the record's rotation (m_kRot), the packet's move vector into the body
    /// (MyPC::vfunc_22, mypc.cpp:987-994, <see cref="Player.SetMoveVector"/>), then StateSkill::FUN_1417ec630 with the
    /// packet's two flags (<see cref="OwnSyncStep"/>).
    /// </summary>
    void OwnSkillSync(Ms2.Net.Packets.SkillSync s)
    {
        if (player == null) return;
        bool running = ownCast != null && (object)player.SkillSequence == ownSequence;
        if (running && ownCast.CastId == s.CastUid && ownCast.Motion == s.Motion)
        {
            ownCast.Rotation = s.Rotation;
            player.SetMoveVector(new Vector3(s.Move.X, s.Move.Y, s.Move.Z));
            OwnSyncStep(player, s.A, s.B);
            return;
        }
        var r = SkillCast.FromServer(hudModel?.Tables.Skills.GetSkillData((uint)s.SkillId), s.Level, s.CastUid, s.Motion, s.Position,
            s.Direction, s.Rotation.Z, s.Speed, Net.LiveSession.CastTick());
        if (r != null) StartServerOwnCast(r, running, true);
    }

    /// <summary>
    /// StateSkill::FUN_1417ec630 @0x1417ec630 (stateskill.cpp:1419-1480) for the own running cast (<see cref="SkillLoop.Sync"/>):
    /// charging after a loopend turns the owner to the record's rotation (SetTargetYaw / vfunc_21, :1439-1440), m_nAttack 0
    /// and plays the loop sequence again from m_fLoopStart (no charge tick, :1451) at m_fSpeed, forced, so AnimActivated's
    /// combo ticks come again from the state's start tick, FUN_1417f1a90 arms the loop's move phases (:1453) and the PC's effect
    /// objects play from their loopstart (PC::FUN_141663be0, :1455); the start flag outside m_bLoop plays the sequence from its
    /// "charging_attack" key (:1465-1472) with m_b112 off (:1474).
    /// Left out: the camera mode 10 yaw (FUN_141489940 == 10, FUN_1417f4ea0, :1432-1435) is unreachable. Mode 10
    /// (CFPSCameraMode, camera.cpp:2039) is entered only by the developer camera keys (CameraMgr::FUN_140aea7f0,
    /// camera.cpp:1952-1988) and by camera cubes that no item installs, and the map camera is 2 or 0x12 (LoadMapCamera,
    /// camera.cpp:1865-1897); see <see cref="Ms2.Ui.Hud.OwnTagMagics"/>.Add and Field.cs's ground effect gate.
    /// </summary>
    void OwnSyncStep(Player me, bool charge, bool start)
    {
        float chargingAttack = ownChargingAttackKey >= 0 ? ownChargingAttackKey : (float)(me.Anim?.CurrentAnimationLength ?? 0);
        switch (ownLoop.Sync(charge, start, chargingAttack))
        {
            case SkillLoop.SyncStep.Loop:
                float rad = Mathf.DegToRad(ownCast.Rotation.Z);   // MS2 forward (sin z, -cos z) is godot (sin z, 0, cos z)
                me.Face(new Vector3(Mathf.Sin(rad), 0, Mathf.Cos(rad)));
                ownAttack = 0;
                ActivateOwnComboTicks(me, ownLoop.Speed, false);
                me.SeekSkillSequence(ownLoop.LoopStart, true);
                me.SeekEffectObjects(ownLoop.Speed);
                ownKeyPos = Ms2.Net.Replay.SkillMotion.KeysFromStart;
                ownPointTime = OwnPointTime(me);
                break;
            case SkillLoop.SyncStep.ChargingAttack:
                ownWindow.Ended = false;
                SeekOwnRelease(chargingAttack);
                break;
        }
    }

    /// <summary>
    /// OnSkillUse @0x141717b40 (scenestategame.cpp:3297) for the own player, whose casts the server sends back: the packet's
    /// record (<see cref="SkillCast.FromServer"/>) through FUN_141673b40 (:3341, <see cref="StartServerOwnCast"/>); the own
    /// cast's own echo is kept already and changes nothing.
    /// </summary>
    void OwnSkillUse(Ms2.Net.Packets.SkillUse u)
    {
        if (player == null) return;
        bool running = ownCast != null && (object)player.SkillSequence == ownSequence;
        var r = SkillCast.FromServer(hudModel?.Tables.Skills.GetSkillData((uint)u.SkillId), u.Level, u.CastUid, u.Motion,
            new System.Numerics.Vector3(u.Position.X, u.Position.Y, u.Position.Z), u.Direction, u.Rotation.Z, u.Speed,
            Net.LiveSession.CastTick());
        if (r != null) StartServerOwnCast(r, running, false);
    }

    /// <summary>
    /// PCBase::FUN_141673b40 -> StateSkill::PlayCastStartEffect (stateskill.cpp:1820-1838) for a server cast's record: a dead
    /// owner returns at once; a level with a sequence whose cast id and motion the PC keeps enters no state
    /// (<see cref="OfferOwnRecord"/>), one it does not keep empties the kept list, stays in it alone and enters the skill state
    /// with it (vfunc_59(0x10)): the record's motion sequence at the state's speed (GetMotionSpeedScale, :2248), from the
    /// record's direction and rotation, and its attacks (<see cref="StartOwnAttacks"/>), as the own cast's state. A level
    /// without a sequence has its motion effect inserted on the PC.
    /// The insert runs for the own SkillUse (<see cref="OwnSkillUse"/>) and the sync alike, as the client's handlers call it:
    /// the own cast itself inserts nothing, so a cast that sends no SkillUse (the ride / pet item, a state skill) plays no
    /// cast-start effect, and a plain skill's effect plays when the server answers.
    /// </summary>
    void StartServerOwnCast(CastRecord r, bool running, bool sync)
    {
        bool? offer = OfferOwnRecord(r);
        if (offer == false) return;
        if (offer == true) ExitOwnStateForCast(r);   // the old state's exit before the body turns
        castMotions ??= Ms2.Formats.World.SkillTable.For(assets.Packs);
        var motion = castMotions.Motion((int)r.Skill.Id, r.Level.Level, r.Motion);
        if (motion == null) return;
        bool played = false;
        if (offer == true && !string.IsNullOrEmpty(motion.SequenceName))
        {
            played = player.PlaySkillSequence(motion.SequenceName, SkillCast.MotionSpeedScale(r, OwnAttackSpeed(), OwnMapType()),
                OwnCastMove((int)r.Skill.Id, r.Level.Level, r.Motion, r.Direction, r.TargetDistance), r.Rotation.Z, r.Skill,
                motion.WeaponSequenceName, r.AttachId, r.AttachNode, motion);
            // AnimActivated's offset (stateskill.cpp:771): the charge tick of a skill state this one follows, none otherwise
            if (!running) ownLoop.LeaveSkillState();   // (a cut record's exit above cleared it already)
            if (played) StartOwnAttacks(player, r);
        }
        // the motion effect on the player as the cast's state keeps it (AnimActivated, stateskill.cpp:750-761), or inserted on
        // it for a motion without a sequence (PlayCastStartEffect :1829-1838)
        // (kept on the state's owner, the mount while riding; inserted on the PC, pOwner, :1834)
        if (!string.IsNullOrEmpty(motion.MotionEffect) && Net.LiveSession.Instance is { } live && player.Visual != null)
        {
            if (played) ownTagIds.Motion = live.SpawnKeptEffect(motion.MotionEffect, player.CasterVisual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
            else if (offer == null && ownEchoGate.Take(r.CastId, r.Motion, sync))   // once per cast: see CastStartEchoGate
            {
                int fx = live.SpawnKeptEffect(motion.MotionEffect, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
                if (Ms2Godot.Net.LiveSession.LiveCheck)
                    GD.Print($"cast: skill {r.Skill.Id} cast-start effect {motion.MotionEffect}{(fx == 0 ? " did not spawn" : "")} on the server's {(sync ? "sync" : "SkillUse")}");
                live.ReleaseKeptEffect(fx);
            }
        }
        if (Ms2Godot.Net.LiveSession.LiveCheck && offer == true)
            GD.Print($"cast: skill {r.Skill.Id} motion {r.Motion} {(sync ? "started" : "used")} by the server{(played ? ", its attacks run" : "")}");
    }

    /// <summary>
    /// StateSkill::PlayCastStartEffect's start (stateskill.cpp:1820-1826): false when the owner is dead (it returns at once), null
    /// when the level has no sequence (the motion effect branch); else PCBase::FUN_141673ce0 on the own kept records
    /// (<see cref="Ms2.Ui.Skills.KeptCastRecords.Offer"/>): false when the cast id and motion are kept, true when the list now
    /// holds the packet's record alone.
    /// </summary>
    bool? OfferOwnRecord(CastRecord r)
    {
        if (Net.LiveSession.Instance is not { } live) return null;
        if (live.Me.Dead) return false;
        if (!r.Level.HasSequenceName) return null;
        return live.OwnKept.Offer(r);
    }

    /// <summary>Each frame: CSkillSystem::Update's cooldown part at the server tick (0 B/frame).</summary>
    void TickCooltimes()
    {
        if (Net.LiveSession.Instance is not { } live) return;
        var cool = live.Cooltimes;
        if (!ReferenceEquals(cool, cooltimesLevelWired)) { cooltimesLevelWired = cool; cool.UseJobSystem(EnsureSlotJobs); }
        if (playerInfo != null && !ReferenceEquals(cool, cooltimesWired)) WireCooltimes(cool);
        cool.Update((uint)Net.LiveSession.CastTick());
    }

    Ms2.Ui.Skills.SkillCooltimes cooltimesWired, cooltimesLevelWired;

    /// <summary>The cooldown start and end events (UIStatusEventDispatcher FUN_141b0e260 / FUN_141b0e2f0) reach the quick slots
    /// (UIMainPlayerInfo vfunc_oa0_25 / 26). Wired once per session's table (the level cooldowns, which the table's own restarts read, are wired in TickCooltimes without the window).</summary>
    void WireCooltimes(Ms2.Ui.Skills.SkillCooltimes cool)
    {
        if (cooltimesWired != null)
        {
            cooltimesWired.Started -= playerInfo.OnCooldownStarted;
            cooltimesWired.Ended -= playerInfo.OnCooldownEnded;
            cooltimesWired.Started -= BagCooldownStarted;
            cooltimesWired.Ended -= BagCooldownEnded;
            cooltimesWired.SlotRefresh -= playerInfo.QueueSlotRefresh;
            if (cooldownFeedbackTracker != null)
            {
                cooltimesWired.Started -= cooldownFeedbackTracker.OnCooldownStarted;
                cooltimesWired.Ended -= cooldownFeedbackTracker.OnCooldownEnded;
            }
        }
        cooltimesWired = cool;
        cool.Started += playerInfo.OnCooldownStarted;
        cool.Ended += playerInfo.OnCooldownEnded;
        cool.Started += BagCooldownStarted;
        cool.Ended += BagCooldownEnded;
        cool.SlotRefresh += playerInfo.QueueSlotRefresh;
        if (cooldownFeedbackTracker != null)
        {
            cool.Started += cooldownFeedbackTracker.OnCooldownStarted;
            cool.Ended += cooldownFeedbackTracker.OnCooldownEnded;
            cooldownFeedbackTracker.OnQuickSlotsChanged();
        }
    }

    /// <summary>InvenSlot::vfunc_23 / 24 (invenslot.cpp:1664): the same cooldown events reach the bag's slots while it is open, and the pet's
    /// auto-use rows (UIItemAutoUseOptionDialog vfunc_oa0_25 / 26, uiitemautouseoptiondialog.cpp:566-582), and the
    /// pet bag's slots (PetSlot::vfunc_23 / 24, petslot.cpp:360-369).</summary>
    void BagCooldownStarted(ulong key)
    {
        inventory?.OnCooldownStarted(key);
        itemAutoUse?.OnCooldownStarted(key);
        petSystem?.OnCooldownStarted(key);
    }

    void BagCooldownEnded(ulong key)
    {
        inventory?.OnCooldownEnded(key);
        itemAutoUse?.OnCooldownEnded(key);
        petSystem?.OnCooldownEnded(key);
    }

    Ms2.Ui.Skills.SlotWorld bagCooldownWorld;
    ulong bagCooldownFrame = ulong.MaxValue;

    /// <summary>The bag slot's first cooldown draw (ASSlot::FUN_1409c3860, asitemslot.cpp:1032): the world is taken once per frame,
    /// since every slot of a rebuilt bag asks.</summary>
    (float Remain, float Total)? BagItemCooldown(Ms2.Ui.Items.Item item)
    {
        ulong frame = Engine.GetProcessFrames();
        if (bagCooldownWorld == null || bagCooldownFrame != frame) { bagCooldownWorld = QuickSlotWorld(); bagCooldownFrame = frame; }
        return Ms2.Ui.Skills.SkillSlotState.ItemSlotCooldown(bagCooldownWorld, (uint)item.Data.SkillId);
    }

    /// <summary>The quick slots' cooldown reads: the live session's CSkillSystem table at the server tick, idle offline.</summary>
    void SlotCooldowns(SlotWorld w)
    {
        if (Net.LiveSession.Instance is not { } live) return;
        slotCooldownRemain ??= (id, mode) => Net.LiveSession.Instance?.Cooltimes.Remain(id, mode != 0, (uint)Net.LiveSession.CastTick()) ?? 0f;
        slotCooldownTotal ??= id =>
        {
            float total = 0; bool byGroup = false;
            Net.LiveSession.Instance?.Cooltimes.Remain(id, true, (uint)Net.LiveSession.CastTick(), out _, out total, out byGroup);
            return (total, byGroup);
        };
        slotRechargeRemain ??= s => Net.LiveSession.Instance?.Cooltimes.RechargeRemain(s) ?? 0;
        w.CooldownRemain = slotCooldownRemain;
        w.CooldownTotal = slotCooldownTotal;
        w.RechargeRemain = slotRechargeRemain;
    }
}
