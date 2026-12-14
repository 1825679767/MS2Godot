using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>
/// The item the local pc holds (PC::m_spItem1040, GetHeldItem), set and let go by PC::FUN_14165f1f0 (@0x14165f1f0,
/// pc.cpp:3434-3460). While one is held the action key does nothing (Unk_ActionKeyManager::ActivateCurrentAction,
/// actionkeyobject.cpp:619-620).
/// The held item's skill (CItemData::FUN_14053dc90, ItemData.ObjectWeaponSkillId) is cast by the skill state, which lets the
/// item go: <see cref="CastSent"/>, <see cref="EnterSkill"/> and <see cref="LeaveSkill"/>.
/// Each other pc has its own (the game's RemoteLayer: AddUser, ResponseCube for its id).
/// The held item's model is worn on layer 5 by any pc (PC::vfunc_127, <see cref="WornEquip"/>, the game's EquipApplier).
/// </summary>
public sealed class HeldItem
{
    /// <summary>The held item's id, 0 when none is held.</summary>
    public int ItemId { get; private set; }
    public bool Held { get; private set; }
    /// <summary>PC::m_n1050 (FUN_14165f130 sets it, FUN_14165f150 reads it, pc.cpp:1923-1926): set when an item is held, cleared
    /// when it is let go or its skill was sent (<see cref="CastSent"/>). The held item's skill is cast only while it is set
    /// (CKeyTable::GetSkillIdByKey keytable.cpp:1466-1471, MyPC::FUN_141525580 mypc.cpp:2476-2477, FUN_14176a8c0
    /// skillslot.cpp:3331-3332).</summary>
    public bool CastFlag { get; private set; }
    /// <summary>The held item as an equip of the right hand (the CItem FUN_14165f1f0 makes, Variant 5, on layer 5 through
    /// vfunc_127), null when none is held. PC::UpdateWeaponAction and GetNormalAttackSkillId take it first for both hands.</summary>
    public EquipItem Equip { get; private set; }
    /// <summary>The held item as worn by PC::vfunc_127 (pc.cpp:1399-1412): only an item with a model preset
    /// (<paramref name="wornLayer"/> not null) goes into the equipment, on layer 5 (FUN_14165f1f0 gives it Variant 5,
    /// CEquipment::FUN_1411ec190 puts its groups in their slots at that layer); null when none is held or it has no model.</summary>
    public EquipItem WornEquip(Func<int, int?> wornLayer) => Held && wornLayer(ItemId) != null ? Equip : null;

    /// <summary>Raised when an item is held or let go: for MyPC FUN_14165f1f0 queues the quick slot refresh (FUN_1419f37f0(1),
    /// pc.cpp:3447 and :3457).</summary>
    public event Action Changed;

    /// <summary>The held item's skill (CItemData::FUN_14053dc90, <see cref="Items.ItemData.ObjectWeaponSkillId"/>), 0 without
    /// one or when its data is missing.</summary>
    public int Skill(Func<int, Items.ItemData> item) => Held && ItemId != 0 ? item(ItemId)?.ObjectWeaponSkillId ?? 0 : 0;

    /// <summary>The held item's skill while m_n1050 is set (<see cref="CastFlag"/>), else 0: what CKeyTable::GetSkillIdByKey
    /// (keytable.cpp:1466-1471) and FUN_14176a8c0 (skillslot.cpp:3329-3336) compare.</summary>
    public int CastSkill(Func<int, Items.ItemData> item) => CastFlag ? Skill(item) : 0;

    /// <summary>FUN_14165f1f0(itemId, 1) (:3436-3447): the item is made from the item data (CItem::FUN_140523c40); when that
    /// fails nothing changes, else it becomes the held item, m_n1050 is set and the quick slots are refreshed.</summary>
    public bool Hold(int itemId, bool itemExists)
    {
        if (!itemExists) return false;
        ItemId = itemId;
        Held = true;
        Equip = new EquipItem { Id = itemId, Slot = EquipSlot.RH, Amount = 1, Variant = 5 };   // SetVariant(5), :3443
        CastFlag = true;
        Changed?.Invoke();
        return true;
    }

    /// <summary>FUN_14165f1f0(0, 0) (:3448-3458): the held item, if any, is let go, m_n1050 cleared and the quick slots
    /// refreshed; without one nothing changes.</summary>
    public void Release()
    {
        if (!Held) return;
        ItemId = 0;
        Held = false;
        Equip = null;
        CastFlag = false;
        Changed?.Invoke();
    }

    /// <summary>StateSkill::FUN_1417ebc00 after the Skill send (stateskill.cpp:2114-2119): a main type 4 skill that is the held
    /// item's (<paramref name="heldSkill"/>) clears m_n1050, so the item's skill is not cast twice. Returns whether it was cleared.</summary>
    public bool CastSent(int mainType, int skillId, int heldSkill)
    {
        if (!Held || mainType != 4 || heldSkill != skillId) return false;
        CastFlag = false;
        return true;
    }

    /// <summary>StateSkill::vfunc_4 (stateskill.cpp:481-483): the own pc entering the skill state lets the held item go when the
    /// skill has m_bReleaseObjectWeapon (SkillData.ReleaseObjectWeapon), without a send (FUN_14165f1f0(0, 0)).</summary>
    public bool EnterSkill(bool releaseObjectWeapon)
    {
        if (!Held || !releaseObjectWeapon) return false;
        Release();
        return true;
    }

    /// <summary>StateSkill::vfunc_5 (stateskill.cpp:548-555) and vfunc_7 (:585-589), the own pc leaving the skill state of
    /// <paramref name="skillId"/>: when the held item's skill (<paramref name="heldSkill"/>) is that skill, PC::SendRequestCube
    /// lets it go and sends RequestCube 0x12.</summary>
    public bool LeaveSkill(int skillId, int heldSkill, Action<IOutPacket> send)
    {
        if (!Held || heldSkill != skillId) return false;
        return SendRequestCube(send);
    }

    /// <summary>PC::vfunc_12 (pc.cpp:853-855): the AddUser i32 (PC::FUN_14165f090 = m_n1038, scenestategame.cpp:11218) is
    /// held when nothing is held and it isn't 0.</summary>
    public bool AddUser(int heldObject, bool itemExists)
    {
        if (Held || heldObject == 0) return false;
        return Hold(heldObject, itemExists);
    }

    /// <summary>A state's vfunc_4 for the local pc (FUN_1417b84b0): the states that start with PC::SendRequestCube.
    /// Rope, Climb, Ladder, Talk and the emotions test GetHeldItem first, Ride, Dead, Glide, Swim and SwimDash don't; SendRequestCube tests it
    /// itself, so the result is the same. Every other state sends nothing.</summary>
    public bool EnterState(HeldItemState state, Action<IOutPacket> send) => state switch
    {
        HeldItemState.Ride => SendRequestCube(send),            // StateRide::vfunc_4 (statemanager.cpp:1095)
        HeldItemState.Rope => SendRequestCube(send),            // StateRope::vfunc_4 (statemanager.cpp:1238-1239)
        HeldItemState.Climb => SendRequestCube(send),           // StateClimb::vfunc_4 (state.cpp:1040-1041)
        HeldItemState.Ladder => SendRequestCube(send),          // StateLadder::vfunc_4 (stateladder.cpp:163-164)
        HeldItemState.Dead => SendRequestCube(send),            // StateDead::vfunc_4 (statedead.cpp:152)
        HeldItemState.Glide => SendRequestCube(send),           // StateGlide::vfunc_4 (stateglide.cpp:140), past its overlap return
        HeldItemState.Emotion => SendRequestCube(send),         // StateEmotion::vfunc_4 (stateemotionidle.cpp:214-215)
        HeldItemState.TriggerEmotion => SendRequestCube(send),  // StateTriggerEmotion::vfunc_4 (stateemotionidle.cpp:390-391)
        HeldItemState.Hold => SendRequestCube(send),            // StateHold::vfunc_4 with its data (stateholddata.cpp:177-180)
        HeldItemState.Summon => SendRequestCube(send),          // StateSummon::vfunc_4 (statesummon.cpp:259-264)
        HeldItemState.Recall => SendRequestCube(send),          // StateRecall::vfunc_4 (statesummon.cpp:495-501)
        HeldItemState.AutoInteraction => SendRequestCube(send), // StateAutoInteraction::vfunc_4 (stateinteractdata.cpp:690-695)
        HeldItemState.TreeWatering => SendRequestCube(send),    // StateTreeWatering::vfunc_4 (statetreewateringcontext.cpp:114-118)
        HeldItemState.SwimDash => SendRequestCube(send),        // StateSwimDash::vfunc_4 (stateswimdash.cpp:96-98), after its fallback too
        HeldItemState.Swim => SendRequestCube(send),            // StateSwim::vfunc_4 (stateswim.cpp:94-96), for the local pc always
        HeldItemState.TaxiCall => SendRequestCube(send),        // StateTaxiCall::vfunc_4 with its data (statetaxicalldata.cpp:179-184)
        HeldItemState.CashCall => SendRequestCube(send),        // StateCashCall::vfunc_4 with its data (statecashcalldata.cpp:173-178)
        HeldItemState.HomeConvenient => SendRequestCube(send),  // StateHomeConvenient::vfunc_4 (statehomeconvenient.cpp:258-263)
        HeldItemState.CoupleEmotion => SendRequestCube(send),   // StateCoupleEmotion::vfunc_4 (statecoupleemotion.cpp:418-420), before its data test
        HeldItemState.Homemade => SendRequestCube(send),        // StateHomemade::vfunc_4 (statehomemade.cpp:157-159)
        HeldItemState.Nurturing => SendRequestCube(send),       // StateNurturing::vfunc_4 (statenurturing.cpp:176-179)
        HeldItemState.Talk => SendRequestCube(send),            // StateTalk::vfunc_4 (statetalk.cpp:124-126)
        HeldItemState.TriggerFollowNpc => SendRequestCube(send), // StateTriggerFollowNpc::vfunc_4 (stateemotionidle.cpp:502-505), before its data test
        HeldItemState.Grab => SendRequestCube(send),            // StateGrabTarget::vfunc_4 with its data (statedatagrabtarget.cpp:95-100)
        HeldItemState.InteractionNpc => SendRequestCube(send),  // StateInteractionNpc::vfunc_4 (stateinteractdata.cpp:600-605), with or without its data
        _ => false,
    };

    /// <summary>The PC state ids (PC ctor, pc.cpp:668-721) whose vfunc_4 lets go of the own pc's held item with no state data,
    /// as OnUserState enters them (vfunc_59(state, 0, 0, 0), scenestategame.cpp:5759-5771): 8 ladder, 9 rope, 0xb emotion, 0xc dead,
    /// 0x16 talk, 0x1a npc interaction, 0x1b swim, 0x1c swim dash, 0x1d climb, 0x1e glide, 0x21 ride, 0x26 summon, 0x2c recall, 0x35 trigger emotion,
    /// 0x37 homemade, 0x39 auto interaction, 0x3a couple emotion, 0x3e tree watering, 0x40 nurturing, 0x46 trigger follow npc.
    /// The states that release only with their data (0x19 interaction, 0x20 hold, 0x25 taxi call, 0x2a cash call, 0x2b grab,
    /// 0x36 home convenient, 0x47 wedding emotion) go to idle here and keep it. Glide's capsule overlap return before its release
    /// (stateglide.cpp:136-139) is not tested here.</summary>
    public static HeldItemState ForStateId(int state) => state switch
    {
        8 => HeldItemState.Ladder,
        9 => HeldItemState.Rope,
        0xb => HeldItemState.Emotion,
        0xc => HeldItemState.Dead,
        0x1b => HeldItemState.Swim,
        0x1c => HeldItemState.SwimDash,
        0x16 => HeldItemState.Talk,
        0x1a => HeldItemState.InteractionNpc,
        0x1d => HeldItemState.Climb,
        0x1e => HeldItemState.Glide,
        0x21 => HeldItemState.Ride,
        0x26 => HeldItemState.Summon,
        0x2c => HeldItemState.Recall,
        0x35 => HeldItemState.TriggerEmotion,
        0x37 => HeldItemState.Homemade,
        0x39 => HeldItemState.AutoInteraction,
        0x3a => HeldItemState.CoupleEmotion,
        0x3e => HeldItemState.TreeWatering,
        0x40 => HeldItemState.Nurturing,
        0x46 => HeldItemState.TriggerFollowNpc,
        _ => HeldItemState.Other,
    };

    /// <summary>OnUserState (@0x141721940, scenestategame.cpp:5759-5771) for the local pc: vfunc_59(state) enters the
    /// state, so its vfunc_4 runs (<see cref="EnterState"/>). The first vfunc_59 runs for every state (exe 0x1417219dc), and
    /// PC::vfunc_124 (pc.cpp:1197-1203) lets state 12 in on a live pc too, so StateDead lets go whether or not the pc is dead; a
    /// dead pc's other states are refused there, but it let go when it died. Returns whether 0x12 was sent.</summary>
    public bool UserState(int state, Action<IOutPacket> send) => EnterState(ForStateId(state), send);

    /// <summary>
    /// OnResponseCube's held-item modes for the pc whose object id is <paramref name="pcId"/> (FindPCById: a packet for
    /// another id is not this pc's):
    /// <list type="bullet">
    /// <item>0x11, error 0 (scenestategame.cpp:10149-10165): GetCubeByKey(cube key); a cube with a weapon takes the value
    /// and the pc holds the item (FUN_14165f1f0(item, 1)). <paramref name="cubeHasWeapon"/> is that lookup; null: the cube
    /// map's weapons are not known, so nothing is held.</item>
    /// <item>0x12, error 0 (:10179-10186): the pc's held item is let go.</item>
    /// </list>
    /// The cube's away until the answer's tick (CubeMapInformationService::FUN_1410caf20) is CubeCellMap.AwayOnHold.
    /// The cube weapon's value (ObjectWeaponInfo +0x1c) is CubeCellMap.WeaponRespawnTick.
    /// STILL-OPEN: the cube map's weapon components have no port (the Liftable side).
    /// </summary>
    public bool ResponseCube(ResponseCubeHeldItem m, int pcId, Func<int, bool> cubeHasWeapon, bool itemExists)
    {
        if (m == null || m.Error != 0 || m.Id != pcId) return false;
        if (m.Mode == ResponseCubeHeldItem.ModeRelease) { Release(); return true; }
        if (m.Mode == ResponseCubeHeldItem.ModeHold && cubeHasWeapon != null && cubeHasWeapon(m.CubeKey))
            return Hold(m.ItemId, itemExists);
        return false;
    }

    /// <summary>PC::SendRequestCube (@0x14165f170, pc.cpp:1929-1937): nothing without a held item; else it is let go and
    /// RequestCube 0x12 is sent.</summary>
    public bool SendRequestCube(Action<IOutPacket> send)
    {
        if (!Held) return false;
        Release();
        send(new HeldItemReleaseRequest());
        return true;
    }
}

/// <summary>The local pc's states whose vfunc_4 calls PC::SendRequestCube (see <see cref="HeldItem.EnterState"/>).</summary>
public enum HeldItemState { Other, Ride, Rope, Climb, Ladder, Dead, Glide, Emotion, TriggerEmotion, Hold, Summon, Recall, AutoInteraction, TreeWatering, SwimDash, Talk, TriggerFollowNpc, Grab, Swim, TaxiCall, CashCall, HomeConvenient, CoupleEmotion, Homemade, Nurturing, InteractionNpc }
