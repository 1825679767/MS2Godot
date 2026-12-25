using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every place in game/ that creates an effect (an effect xml played, spawned or inserted, a soundMusic part, a hit sound,
/// an event voice)
/// is in the reviewed table below with the object kind it passes and the client's kind for the same owner. The client puts
/// the owner's WorldService::GetObjectKind (@0x141bd1a10, worldservice_1.cpp:6304-6309: MyPC::vfunc_58 1, mypc.cpp:1247;
/// PCBase::vfunc_58 3, pcbase.cpp:1092; Ridee::vfunc_58 the rider's, ridee.cpp:539-545; an npc 5, a boss 6) or a fixed
/// kind in the effect target's m_nKind (NoticeMessage's default is 9, unit_140a52ef0_noticemessageaccessors.cpp:22). The
/// kind decides the onlyCasterMyPC filter, the soundMusic gate (kind &lt;= 1), the view distance row of effectOption.xml
/// and forceHearDistance (effectservice.cpp:245-331). No entry point has a default kind, so a new site must name one;
/// a new site fails here until it is reviewed and added. The scene checks under game/tests/ are not scanned.
/// </summary>
public class EffectCasterKindSiteTests
{
    /// <summary>A reviewed site: the file under game/, a text its statement holds, the kind text the call passes, and the
    /// client's kind for that owner with its cite.</summary>
    sealed record Site(string File, string Key, string Kind, string Client);

    const string PassThrough = "passes its caller's kind (the callers are rows of this table)";

    static readonly Site[] Reviewed =
    {
        // the own PC: MyPC::vfunc_58 1
        new("scripts/movement/PlayerFace.cs", "int h = Net.LiveSession.Instance?.SpawnKeptEffect(file, Visual,", "CasterMyPc",
            "1: an emotion's effect on the own pc, kept until the next face play clears it (FUN_1411a49c0 with the pc as the actor, object kind 1)"),
        new("net/LiveSession.cs", "deathEffect.Start(SpawnKeptEffect(path, player.Visual,", "CasterMyPc",
            "1: StateDead's revive-in-place effect started at the own PC (SetActor) and kept as m_nEffect (statedead.cpp:155-160)"),
        new("net/LiveSession.cs", "int KeepOnBody(string fx) => player == found && found.Visual != null ? SpawnKeptEffect(fx, found.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc)", "CasterMyPc",
            "1: the own emotion states' state effects (StateEffectMgr::GetEffects, FUN_1411a49c0 with SetActor), kept in State m_ids; also the seat effects on the own PC: StateUseFurniture firstEffectStart (stateusefurnituredata.cpp:196-198) and firstEffectEnd, InsertEffect (:329-331)"),
        new("net/LiveSession.SwimDash.cs", "swimDashEffect = SpawnKeptEffect(name, player.Visual,", "CasterMyPc",
            "1: StateSwimDash's dash effect started at the own PC (SetActor) and kept as m_nEffect (FUN_1417fbec0, stateswimdash.cpp:221-233)"),
        new("net/LiveSession.SetEffects.cs", "int id = SpawnKeptEffect(name, player.Visual,", "CasterMyPc",
            "1: the own set effects, started at the own PC (SetActor) and kept per layer until the equip change stops them (CEquipment::FUN_1411eaa00, equipment.cpp:2057-2070)"),
        new("net/RemoteLayer.SetEffects.cs", "int id = SpawnKeptEffect(name, r.Visual,", "CasterOtherPc",
            "3: another PC's set effects, started at that PC (SetActor, GetObjectKind 3 by PCBase::vfunc_58) and kept per layer (CEquipment::FUN_1411eaa00, equipment.cpp:2057-2070)"),
        new("net/LiveSession.SwimDash.cs", "int id = SpawnKeptEffect(name, player.Visual,", "CasterMyPc",
            "1: StateSwim's and StateIdle's kept swim effect (PC::GetSwimEffectName) started at the own PC (SetActor) and kept (stateswim.cpp:330-334, stateidle.cpp:690-694)"),
        new("ui/HudScene.Cast.cs", "ownTagIds.Motion = live.SpawnKeptEffect(fx, me.CasterVisual,", "CasterMyPc",
            "1: the own motion effect kept on the state's owner, the PC or its ridee with the rider's kind (AnimActivated SetActor, stateskill.cpp:750-761; Ridee::vfunc_58, ridee.cpp:539-545)"),
        new("ui/HudScene.Cast.cs", "if (played) ownTagIds.Motion = live.SpawnKeptEffect(motion.MotionEffect, player.CasterVisual,", "CasterMyPc",
            "1: the motion effect of a cast the server started, kept on the state's owner, the PC or its ridee with the rider's kind (stateskill.cpp:750-761, ridee.cpp:539-545)"),
        new("ui/HudScene.Cast.cs", "int fx = live.SpawnKeptEffect(motion.MotionEffect, player.Visual,", "CasterMyPc",
            "1: the same without a sequence, inserted on the PC (stateskill.cpp:1834)"),
        new("ui/HudScene.Cast.cs", "FieldAudio.Instance?.PlayEventVoice(Ms2.Audio.EventSoundTable.TextKeyType(key), player.Gender,", "CasterMyPc",
            "1: the own PC's EventSound key voice, PlayEventVoice's GetObjectKind (effectservice.cpp:1381)"),
        new("net/LiveSession.cs", "FieldAudio.Instance?.PlayEventVoice(Ms2.Audio.EventSoundTable.MyPcResurrection,", "CasterMyPc",
            "1: the own tomb's myPC_Resurrection voice (pc.cpp:3464, effectservice.cpp:1381)"),
        new("ui/HudScene.Cast.cs", "SpawnKeptEffect(fx, v,", "CasterMyPc",
            "1: the own skill state's loop, loop keep, loop end and end effects kept or inserted on the PC (stateskill.cpp:844-860, :2358, :2376, :515-567)"),
        new("ui/HudScene.Cast.cs", "SpawnKeptEffect(path, player.CasterVisual,", "CasterMyPc",
            "1: the own tag effects on the state's owner, the PC or its ridee with the rider's kind (AnimActivated, stateskill.cpp:757; ridee.cpp:539-545)"),
        new("ui/HudScene.Cast.cs", "PlayHitSound(hs.Attack, hs.Defence,", "CasterMyPc", "1: the own hit sound (PlayHitSound, effectservice.cpp:1355)"),
        new("ui/HudScene.Cast.cs", "live.PlayFieldEffect(fx.File,", "CasterMyPc", "1: the own magic's end effect (CMagic, magicdata.cpp:2151)"),
        new("net/LiveSession.Skills.cs", "ReleaseKeptEffect(SpawnKeptEffect(path, visual,", "CasterMyPc",
            "1: a CommonResource effect inserted on the own PC (InsertEffect with SetActor, kind 1: statedead.cpp:161-166, pcbase.cpp:3325-3329, :3416-3422)"),
        new("net/LiveSession.Skills.cs", "remote?.PlayEffect(path, player.GlobalPosition + offset,", "CasterMyPc",
            "1: the own cash-call vehicle effect (StateCashCall::SpawnEffect, statecashcalldata.cpp:418: 1 for the own PC, 3 otherwise; the other PCs' runs in LiveSession.CashCall.cs)"),
        new("net/LiveSession.cs", "ReleaseKeptEffect(SpawnKeptEffect(path, actor,", "CasterMyPc",
            "1: EFFECT_LEVEL_UP (OnLevelUp, scenestategame.cpp:9520-9540) and EFFECT_ADVENTURE_LEVEL_UP (OnPrestige kind 2, :8838-8849) inserted on the own PC or its ridee; the kind is GetObjectKind of the PC, not the ridee"),
        new("net/RemoteLayer.Magics.cs", "int h = fx.SpawnOn(e.File, node, casterKind, danger: danger, opacityGroup: og)", "casterKind",
            "the magic owner's (CMagic, magicdata.cpp:927-931): ownSceneEffects 1, remoteSceneEffects 3, the npc magics' by their owner's NpcLayer.CasterKind"),
        new("net/RemoteLayer.Magics.cs", "int h = fx.SpawnOn(e.File, node, casterKind, points: points, danger: danger, opacityGroup: og)", "casterKind",
            "the magic owner's path segment effects (CMagic::FUN_141462900, magicdata.cpp:1287-1305): ownRayEffects 1, remoteRayEffects 3, the npc magics' by their owner's NpcLayer.CasterKind"),
        new("net/RemoteLayer.Magics.cs", "int h = fx.SpawnOn(e.File, layer.NodeOf(e.TargetId), casterKind, danger: danger, opacityGroup: og)", "casterKind",
            "the magic owner's target keep effect on its target (CMagic::FUN_141464b40, magicdata.cpp:2150: FUN_141bd19d0 of the owner): ownTargetKeepEffects 1, remoteTargetKeepEffects 3, the npc magics' by their owner's NpcLayer.CasterKind"),
        // other PCs: PCBase::vfunc_58 3
        // requests that set no kind: 0 whoever the actor is
        new("net/LiveSession.Glide.cs", "int id = SpawnKeptEffect(name, player.Visual,", "CasterSystem",
            "0: StateGlide's idle or run effect of the glide row, started with the own PC as the actor (SetActor, bFlag31) and no kind, kept as m_nEffect (stateglide.cpp:144-149, :237-258)"),
        new("net/LiveSession.SwimDash.cs", "ownTalkEffect = SpawnKeptEffect(name, player.Visual,", "CasterSystem",
            "0: StateTalk's enchant result effect, started with the own PC as the actor (SetActor) and kind 0, kept as m_n44 (statetalk.cpp:179-197)"),
        new("net/RemoteLayer.cs", "int glideFx = SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterSystem)", "CasterSystem",
            "0: another PC's StateGlide idle or run effect, the same request with no kind and that PC as the actor (stateglide.cpp:142-148, :236-258)"),
        new("net/PcTails.cs", "h = fx.SpawnOn(effect, node, Kind)", "Kind",
            "0 (PcTails.Kind): a PC's additional tail link, the own PC's and another's alike (CTailEffectObject FUN_140acee90 @0x140acee90, taileffectobject.cpp:177-182: SetActor of the owner PC, no kind)"),
        new("net/PcTails.cs", "fx.Insert(effect, new Xform(new Vec3(at.X, at.Y, at.Z), Xform.Identity.R, scale), true, 0, Kind)", "Kind",
            "0 (PcTails.Kind): a tail link's end effect where it stood (FUN_140acf570 @0x140acf570, taileffectobject.cpp:230-256: InsertEffect with no kind)"),
        // the skin window's avatar (AvatarPC, vfunc_58 1, avatarpc.cpp:743-747): its requests set kind 0 themselves
        new("ui/AvatarView.SkinPreview.cs", "m.LoopFx.Start(m.Data.LoopEffect, fx, path => fx.SpawnOn(path, m.Visual,", "CasterSystem",
            "0: the window avatar's mount loopEffect, AvatarRidee::vfunc_12 @0x1409f98e0 with kind 0 and the ridee as the actor (avatarpc.cpp:1365-1371)"),
        new("ui/RideeAvatarView.cs", "mount.LoopFx.Start(loop, fx, path => fx.SpawnOn(path, mount.Visual,", "CasterSystem",
            "0: the mount portrait's loopEffect, the same AvatarRidee::vfunc_12 @0x1409f98e0 (avatarpc.cpp:1365-1371)"),
        new("ui/PetAvatarView.cs", "keepEffect = Effects.SpawnOn(npc.KeepEffect, mount.Visual, npc.IsBoss ?", "CasterBoss : Caster.CasterNpc",
            "6 or 5: a pet window's keepEffect with the npc's kind, a boss's 6, else 5, and the pet's model as the actor (AvatarPet::FUN_1409f8e10 @0x1409f8e10, avatarpc.cpp:1225-1245)"),
        new("ui/AvatarView.SkinPreview.cs", "glideEffect = EffectLayer().SpawnOn(row.EffectIdle, copy,", "CasterSystem",
            "0: the window avatar's glide idle effect, StateGlide's request with kind 0 and the owner as the actor (stateglide.cpp:144-149), entered by AvatarPC::FUN_1409f42a0"),
        new("ui/AvatarView.cs", "EffectLayer().SpawnOn(path, copy, Ms2.Audio.SoundMusicEffectState.CasterOtherPc)", "CasterOtherPc",
            "3: the window avatar's instrument effects (the enter's START_MUSIC and FUN_140ddfc00's state and row effects): the actor is the preview avatar, not the own PC (FUN_1417b8560 = 0), so kind 3 (stateplayinstrumentdata.cpp:481-587)"),
        new("ui/AvatarView.Buffs.cs", "return view.EffectLayer().SpawnOn(effect, view.copy, Ms2.Audio.SoundMusicEffectState.CasterMyPc)", "CasterMyPc",
            "1: the window avatar's cloned keep effects (ClonePC::vfunc_151, clonepc.cpp:580-650): the caster's FUN_141bd19d0 (additionalcli_1.cpp:346), only self-cast effects are cloned and CloneFrom makes the avatar the caster (additionalcli_1.cpp:103-114; AvatarPC::vfunc_58 = 1, avatarpc.cpp:743-747)"),
        new("ui/AvatarView.Gems.cs", "chairEffect = fx.SpawnOn(rod.ChairEffect, copy,", "CasterMyPc",
            "1: the window avatar's fishing chair effect, StateFishing::EquipRod passes WorldService::GetObjectKind(m_pOwner) (statefishingdata.cpp:531-537; AvatarPC::vfunc_58 = 1, avatarpc.cpp:743-747)"),
        new("net/FieldFishingModels.cs", "fx.SpawnOn(effect, v, casterKind)", "casterKind",
            "the PC's GetObjectKind (StateFishing::EquipRod, statefishingdata.cpp:531-537): own PC CasterMyPc (1, LiveSession.Ride.cs), other PC CasterOtherPc (3, RemoteLayer.cs)"),
        new("ui/AvatarView.Gems.cs", "swimEffect = EffectLayer().SpawnOn(SwimGems.EffectName(ActWaterSwim, swimGem, bodyDir == \"male\" ? 0 : 1), copy,", "CasterMyPc",
            "1: the window avatar's swim gem effect, StateSwim::FUN_1417fb440 passes WorldService::GetObjectKind(m_pOwner) (stateswim.cpp:323-336; AvatarPC::vfunc_58 = 1, avatarpc.cpp:743-747)"),
        new("scripts/world/RegionSkills.cs", "=> SpawnOn(effect, actor, casterKind, noCull: false)", "casterKind", PassThrough),
        new("net/LiveSession.CubeLift.cs", "LiftEffectAt = (at, yaw) => PlayFieldEffect(ConstructionGuideLiftEffect(), at, yaw,", "CasterBackground",
            "7: a build guide's lift effect on the guide as its model comes in (CConstructionGuideObject::vfunc_11 @0x1410a36c0, cubecraft_1.cpp:800-805)"),
        // a mount's loopEffect: Ridee::vfunc_12 (@0x141704c80, ridee.cpp:527-534) passes GetObjectKind of the ridee, which
        // Ridee::vfunc_58 (ridee.cpp:539-545) takes from its rider (the own PC 1, another PC 3)
        new("net/LiveSession.Ride.cs", "p.KeepRideEffect = (path, actor) => SpawnKeptEffect(path, actor,", "CasterMyPc",
            "1: the own mount's loopEffect, the rider's kind (Ridee::vfunc_12 / vfunc_58, ridee.cpp:527-545)"),
        new("net/LiveSession.Ride.cs", "p.EffectKeys.Spawn = path => p.Visual != null ? SpawnKeptEffect(path, p.Visual,", "CasterMyPc",
            "1: a body sequence's ani_eff_ key on the own PC, FUN_1411a49c0 with the PC as the actor, kept in m_vecD28 (pcbase.cpp:1019-1031; MyPC::vfunc_58 1, mypc.cpp:1247)"),
        new("net/RemoteLayer.Ride.cs", "m.LoopFx.Start(m.Data.LoopEffect, RegionFx, path => SpawnKeptEffect(path, m.Visual,", "CasterOtherPc",
            "3: another PC's mount loopEffect, the rider's kind (Ridee::vfunc_12 / vfunc_58, ridee.cpp:527-545)"),
        new("net/RemoteLayer.Casts.cs", "OutOfSight(owner) ? 0 : SpawnKeptEffect(fx, actor,", "CasterOtherPc",
            "3: a user's skill state effects kept on the state's owner (the user, or its ridee with the rider's kind, ridee.cpp:539-545), tag, motion, loop and loop keep (stateskill.cpp:750-761, :844-860, :2358), past the sight test (:2790-2807)"),
        new("net/RemoteLayer.Casts.cs", "ReleaseKeptEffect(SpawnKeptEffect(fx, actor,", "CasterOtherPc",
            "3: a user's skill effects inserted: the motion effect of a level without a sequence on the user (:1834), the loop end (:2376) and end (:515-567) effects on the state's owner (the user, or its ridee with the rider's kind)"),
        new("net/RemoteLayer.cs", "int h = SpawnKeptEffect(file, visual,", "CasterOtherPc",
            "3: an emotion's effect on another PC, kept until its face's next play or its teardown clears it (FUN_14166ef10, pcbase.cpp:3712-3720: FUN_1411a49c0 with the PC as the actor, GetObjectKind 3 by PCBase::vfunc_58, :1092)"),
        new("net/RemoteLayer.cs", "int h = SpawnKeptEffect(fx, visual,", "CasterOtherPc",
            "3: a state's effects of StateEffectPC.xml kept on another PC until the state's entry or exit stops them (StateEffectMgr::GetEffects, stateeffectmgr.cpp:138-144: FUN_1411a49c0 with the PC as the actor and its GetObjectKind, 3 by PCBase::vfunc_58)"),
        new("net/LiveSession.Ride.cs", "int h = p.Visual != null ? SpawnKeptEffect(path, p.Visual,", "CasterMyPc",
            "1: StatePlayInstrument's kept state and row effects on the own PC (FUN_140ddfc00, stateplayinstrumentdata.cpp:481-587, m_nObject 1 for the own PC)"),
        new("net/RemoteLayer.cs", "int instIns = SpawnKeptEffect(fx, visual,", "CasterOtherPc",
            "3: StatePlayInstrument's START_MUSIC / STOP_MUSIC inserted on another PC (vfunc_4 / vfunc_5, stateplayinstrumentdata.cpp:323-327, :375-379, m_nObject 3)"),
        new("net/RemoteLayer.cs", "int instKeep = SpawnKeptEffect(fx, visual,", "CasterOtherPc",
            "3: StatePlayInstrument's kept state and row effects on another PC (FUN_140ddfc00, stateplayinstrumentdata.cpp:481-587, m_nObject 3)"),
        new("net/RemoteLayer.cs", "pc.EffectKeys.Insert = fx => ReleaseKeptEffect(SpawnKeptEffect(fx, visual,", "CasterOtherPc",
            "3: a body sequence's effect_ key on another PC, InsertEffect with the PC's object kind (PCBase::TextKeyEvent, pcbase.cpp:1009-1018; GetObjectKind 3 by PCBase::vfunc_58, :1092)"),
        new("net/RemoteLayer.cs", "pc.EffectKeys.Spawn = fx => SpawnKeptEffect(fx, visual,", "CasterOtherPc",
            "3: a body sequence's ani_eff_ key on another PC, FUN_1411a49c0 with the PC as the actor, kept in m_vecD28 (pcbase.cpp:1019-1031)"),
        new("net/RemoteLayer.Magics.cs", "int h = SpawnKeptEffect(name, r.Visual,", "CasterOtherPc",
            "3: StateSwim's and StateIdle's kept swim effect (PC::GetSwimEffectName of that PC) started at another PC (SetActor) and kept, with no sight test (stateswim.cpp:330-334, stateidle.cpp:690-694)"),
        new("net/RemoteLayer.Magics.cs", "st.ActorEffect = (fx, kind) => SpawnKeptEffect(fx, actor,",
            "kind == 0 ? Ms2.Audio.SoundMusicEffectState.CasterSystem : Ms2.Audio.SoundMusicEffectState.CasterOtherPc",
            "0 or 3: another PC's state effects kept on the state's owner (SetActor) with the query's m_nObject: StateTalk's enchant result 0 (statetalk.cpp:160-197), StateTransform's fitting doll the owner's GetObjectKind, 3 (statetransform.cpp:56-60)"),
        new("net/RemoteLayer.Magics.cs", "st.EventSound = key => FieldAudio.Instance?.PlayEventVoice(", "CasterOtherPc",
            "3: a user's EventSound key voice, PlayEventVoice's GetObjectKind (effectservice.cpp:1381)"),
        new("net/RemoteLayer.Magics.cs", "combat.PlayEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), MagicEffectBasis(fx),", "CasterOtherPc",
            "3: a user's magic end effect (CMagic, magicdata.cpp:2151)"),
        new("net/LiveSession.CashCall.cs", "s.remote?.PlayEffect(path, owner.Body.GlobalPosition + new Vector3(dx, 0, -dy),", "CasterOtherPc",
            "3: another PC's cash-call vehicle effect (StateCashCall::SpawnEffect @0x1410238d0, statecashcalldata.cpp:417-419: 1 for the own PC, 3 otherwise)"),
        new("net/RemoteLayer.Ride.cs", "ReleaseKeptEffect(SpawnKeptEffect(path, r.Visual,", "CasterOtherPc",
            "3: another PC's ride-on, ride-off and ride-off-by-skill effects inserted on the rider (PCBase::vfunc_120 / vfunc_121, pcbase.cpp:3324-3330, 3416-3429; GetObjectKind 3)"),
        new("net/RemoteLayer.Ride.cs", "ReleaseKeptEffect(SpawnKeptEffect(path, actor,", "CasterOtherPc",
            "3: EFFECT_LEVEL_UP (scenestategame.cpp:9520-9540) and EFFECT_ADVENTURE_LEVEL_UP (:8838-8849) inserted on another PC or its ridee; the kind is GetObjectKind of the PC (PCBase::vfunc_58), not the ridee"),
        // npcs
        new("net/RemoteLayer.Casts.cs", "ReleaseKeptEffect(SpawnKeptEffect(motion.MotionEffect, n.root,", "kind",
            "the npc's, NpcLayer.CasterKind (CNpc::vfunc_58, 5 or 6; a pet's CPet::vfunc_58, 2 or 4): the motion effect of a level without a sequence, inserted on it (stateskill.cpp:1834)"),
        new("net/RemoteLayer.Casts.cs", "e.Ids.Motion = SpawnKeptEffect(fx.Motion, root,", "kind",
            "the npc's, NpcLayer.CasterKind: its motion effect kept on it (AnimActivated, stateskill.cpp:750-761)"),
        new("net/RemoteLayer.cs", "SpawnKept = (fx, pc, kind) => SpawnKeptEffect(fx, pc, kind)", "kind",
            "6: NpcLayer.OwnerEffectKind, an npc's owner effect (NpcNotice mode 1) kept on its owner pc with m_nObject 6 (CNpc::AttachOwnerEffect @0x141095050, unit_14108e1e0_npcactorandvibrate.cpp:1579-1592)"),
        new("net/RemoteLayer.cs", "InsertOn = (fx, actor, kind) => ReleaseKeptEffect(SpawnKeptEffect(fx, actor, kind)", "kind",
            "NpcLayer: an npc row's createEffect inserted on its body as it comes in, m_nObject 6 for a boss, else 5 (CNpc::vfunc_10, unit_14108e1e0_npcactorandvibrate.cpp:545-560); its dead and damage effects the same way, 6 for a boss, else 5 (CNpc::FUN_141098fb0, SetActor, :2006)"),
        new("net/RemoteLayer.Casts.cs", "ReleaseKeptEffect(SpawnKeptEffect(fx, insertNpcRoot,", "insertNpcKind",
            "the npc's, NpcLayer.CasterKind: its end effect inserted at the state's exit (stateskill.cpp:515-567), its loop end effect at the \"endLoopKeepEffect\" key (PlayLoopEndEffect :2376-2388)"),
        new("net/RemoteLayer.Casts.cs", "keepNpcEffect ??= fx => { int h = SpawnKeptEffect(fx, insertNpcRoot,", "insertNpcKind",
            "the npc's, NpcLayer.CasterKind: its loop effect kept from the \"loopstart\" key (:846-859) and its loop keep effect from the \"startLoopKeepEffect\" key (StartLoopEffect :2358-2372)"),
        new("net/RemoteLayer.Casts.cs", "int h = SpawnKeptEffect(fx, e.Root,", "e.Kind",
            "the npc's, NpcLayer.CasterKind: a tag key's effect kept on it (TextKeyEvent, stateskill.cpp:796-819; FUN_1417f4bc0 tests the sight for object kind 3 only)"),
        new("net/RemoteLayer.NpcMagics.cs", "combat.PlayEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), MagicEffectBasis(fx), kind, danger: hostile,", "kind",
            "the magic owner's, NpcLayer.CasterKind (FUN_141bd19d0: CNpc::vfunc_58 5 or 6, CPet::vfunc_58 2 or 4, 0 for an owner not found): an npc's or pet's magic end effect (CMagic, magicdata.cpp:2151)"),
        new("net/RemoteLayer.Casts.cs", "e.SuperArmor = SpawnKeptEffect(armorFx, root,", "CasterSystem",
            "0: a non-boss npc's NPC_SuperArmor effect kept on it for an armored cast (StateSkill::PlaySuperArmorEffect, stateskill.cpp:1669-1677, m_nKind 0)"),
        new("net/NpcLayer.cs", "FieldAudio.Instance?.PlayHitSound(material,", "relation", "the attacker's relation (NpcLayer.PlayHitSound)"),
        new("net/NpcLayer.cs", "Combat?.PlayEffect(regen, i.Root.GlobalPosition,", "CasterSystem",
            "0: the npc data's regenEffect, inserted at the npc's place with no actor (StateSpawn, statespawn.cpp:114-127; StateRegen, statemanager.cpp:1016-1025)"),
        // buffs' motion effects: the owner's node, the caster's kind
        new("net/RemoteLayer.Buffs.cs", "int h = layer.SpawnKeptEffect(effect, actor, kind, noCull: true, ownerHidden: ownerHidden, danger: HostileOf(casterId),", "kind",
            "the caster's GetObjectKind (WorldService::FUN_141bd19d0, 0 for no object): a buff's keep or overlap keep effect kept on its owner, m_b30 set (AdditionalCli::Update, additionalcli_1.cpp:347, :403)"),
        new("net/RemoteLayer.Buffs.cs", "int inserted = layer.SpawnKeptEffect(effect, actor, kind, ownerHidden: ownerHidden, danger: HostileOf(casterId),", "kind",
            "the caster's GetObjectKind (FUN_141bd19d0, 0 for no object): a buff's start, stop, invoke or overlap start / end effect inserted on its owner (additionalcli_1.cpp)"),
        new("net/RemoteLayer.Buffs.cs", "fx.Insert(e.Effect, e.OwnerId, e.CasterId, e.OwnerHidden, e.Support)", "e.CasterId",
            "the caster's GetObjectKind, taken by the Insert above when it runs: a buff's start effect applied while its npc's body was pending, inserted when the body comes"),
        // tombs and field markers
        new("net/RemoteLayer.cs", "FieldAudio.Instance?.PlayHitSound(1, soundMaterial, 1, at,", "soundMaterial, 1, at",
            "1: FUN_140ade030(1, 1) for the local player's tag hit on a tomb or marker (breakableobject.cpp:233, worldservice_1.cpp:9367)"),
        new("net/RemoteLayer.cs", "FieldAudio.Instance?.PlayHitSound(level, h.HitSound, 1, at,", "h.HitSound, 1, at",
            "1: WorldService::FUN_141bc3560's hit sound for the local player's tag hit on a vibrate object (worldservice_1.cpp:9236-9245)"),
        new("scripts/movement/PlayerTombstone.cs", "FieldAudio.Instance?.PlayHitSound(hitter, State.HitSound, relation,", "relation",
            "Tombstone.PacketSounds' relation, FUN_140ade030's for the Tombstone packet (pc.cpp:3464, breakableobject.cpp:233)"),
        new("scripts/movement/PlayerTombstone.cs", "SpawnKeptEffect(fx[i], this, Ms2.Audio.SoundMusicEffectState.CasterMyPc)", "CasterMyPc",
            "1: FUN_140ae0a90's fixed m_nKind 1 for every tomb's gem effect, the own and the other players' (breakableobject.cpp:797-809)"),
        new("scripts/movement/PlayerTombstone.cs", "window.SpawnOn(fx[i], this, Ms2.Audio.SoundMusicEffectState.CasterMyPc)", "CasterMyPc",
            "1: FUN_140ae0a90's fixed m_nKind 1 for a preview window tomb's gem effect (breakableobject.cpp:797-809)"),
        // system (0)
        new("scripts/world/RegionSkills.cs", "invincibleHandle = SpawnOn(fx,", "CasterSystem", "0: the invincible effect (pc.cpp:3419)"),
        new("net/RemoteInvincible.cs", "fx.SpawnOn(effect, actor,", "CasterSystem", "0: the invincible effect (pc.cpp:3419)"),
        new("scripts/world/TaxiStations.cs", "PlayEffectSoundMusic(part,", "CasterSystem", "0: the taxi's sound music"),
        new("scripts/world/FieldTriggers.cs", "effects.Insert(fx, e.Transform,", "RegionSkills.Insert: CasterSystem",
            "0: a trigger's effect (triggeractioncli.cpp:600, :698, :758)"),
        new("scripts/world/FieldTriggers.cs", "effects.Spawn(e.Get(\"XmlFilePath\")", "RegionSkills.Spawn: CasterSystem",
            "0: a trigger's shown effect (triggeractioncli.cpp:804)"),
        new("net/ReactorLayer.cs", "Fx?.Spawn(effect,", "RegionSkills.Spawn: CasterSystem", "0: a reactor's effect (reactor.cpp:287)"),
        new("scripts/world/LiftTargetMarkers.cs", "effects.Spawn(b.Effect,", "RegionSkills.Spawn: CasterSystem",
            "0: the lift target's marker (liftabletarget.cpp:147)"),
        new("scripts/world/FieldCubes.Sets.cs", "effects.Spawn(effect, p.Entity.Transform,", "RegionSkills.Spawn: CasterSystem",
            "0: a set item's effect and the own house's TROPHY_BUFF at the cube's entity, m_nObject 0 (FUN_1410bf610 :2932, FUN_1410c06b0 :5121, cubemapinformationservice_3.cpp)"),
        new("scripts/world/FieldLiftables.cs", "effects.Spawn(questEffect,", "RegionSkills.Spawn: CasterSystem",
            "0: a lift's quest effect (liftableobject.cpp:242-263)"),
        // world objects (7)
        new("scripts/world/FieldVibrateDraws.cs", "effects.Insert(path, entry.Entity.Transform,", "CasterBackground",
            "7: a vibrate object's effect, the request's kind set to 7 (CEntityVibrator, entityvibrator.cpp:190, :213)"),
        new("scripts/world/FieldCubes.cs", "effects.Insert(regenerateEffect, e.Transform,", "CasterBackground",
            "7: a ground cube's return effect, m_nObject 7 (FUN_1410c9db0, cubemapinformationservice_3.cpp:3654-3656)"),
        new("scripts/world/FieldCubes.cs", "effects.Insert(removeEffect, p.Entity.Transform,", "CasterBackground",
            "7: a placed cube's remove effect at its entity, m_nObject 7 (FUN_1410c1910, cubemapinformationservice_3.cpp:5226-5230)"),
        new("scripts/world/SalePostEffects.cs", "effects.Insert(effect, post.Transform,", "CasterBackground",
            "7: a plot's sale effect at its sale post after an owner change, m_nObject 7 (FUN_1410c4240 :2544-2550, FUN_1410c44b0 :2578-2584, cubemapinformationservice_3.cpp)"),
        new("scripts/world/FieldBreakables.cs", "effects.Insert(dead, e.Transform with { T = m.Position },", "CasterMyPc",
            "1: a breakable's dead effect, FUN_140ae0a90's fixed m_nKind 1 whoever broke it (breakableobject.cpp:323, :797-809)"),
        // interact objects
        new("scripts/world/FieldInteractDraws.cs", "effects.Insert(effect, new Xform(o.Position, Xform.Identity.R, 1), false, 0)",
            "RegionSkills.Insert: CasterSystem", "0: an interact object's remove effect, a one-shot at its position (scenestategame.cpp:6415-6426)"),
        new("scripts/world/FieldInteractDraws.cs", "int h = effects.Spawn(effect, StateAt(o), false, 0, 1)", "false, 0, 1)",
            "1: CInteractObject::vfunc_12's success effect kept as m_nParticle, the local player its actor (interactobject.cpp:647-665)"),
        new("scripts/world/FieldInteractDraws.cs", "int handle = effects.Spawn(effect, StateAt(o), false, 0)", "RegionSkills.Spawn: CasterSystem",
            "0: CInteractObject::ShowStateEffect's state effect, request m_nObject 0 (interactobject.cpp:451-471)"),
        new("scripts/world/FieldInteractDraws.cs", "reactionHandle = effects.Spawn(effect, StateAt(at), false, 0)", "RegionSkills.Spawn: CasterSystem",
            "0: StateInteraction::CreateReactionEffect's interaction effect, request m_nObject 0 (stateinteractdata.cpp:488-515)"),
        // click to move's click mark: MouseClickEffect.Spawn inserts it through the field's RegionSkills with kind 0
        new("scripts/movement/MouseMove.cs", "Ms2.Ui.MouseClickEffect.Spawn(Effects, at)", "RegionSkills.Insert: CasterSystem",
            "0: CMouseController::SpawnClickEffect's one-shot, request m_nObject 0 (mousecontroller.cpp:469-483)"),
        new("net/LiveSession.Fishing.cs", "remote.SpawnKeptEffectAt(path,", "RegionSkills.Spawn: CasterSystem",
            "0: CFishingManager::AddCubeMark's kept fishing cube marker, m_nKind 0 (fishingmanager.cpp:1266)"),
        new("net/LiveSession.Fishing.cs", "remote.SpawnKeptEffectAt(boundPath,", "RegionSkills.Spawn: CasterSystem",
            "0: Unk_FishLine::FUN_140cd8740's kept fish size-class bound effect at cursor landing, m_nKind 0 (fishingmanager.cpp:416-420)"),
        new("net/LiveFishingVisuals.cs", "remote.SpawnKeptEffect(LineEffect, vis.FloatRoot, Ms2.Audio.SoundMusicEffectState.CasterSystem,", "CasterSystem",
            "0: CFishingGuideObject::vfunc_11's effect A (FISHING_LINE_EFFECT) on the guide, or the owner PC for a guide player; the request sets no kind (cubecraft_1.cpp:1034-1056)"),
        new("net/RemoteLayer.cs", "combat.PlayEffectOn(fx, actor, self ?", "self ? Ms2.Audio.SoundMusicEffectState.CasterMyPc : Ms2.Audio.SoundMusicEffectState.CasterOtherPc",
            "the job change's PC: GetObjectKind, the own PC 1, another 3 (Job mode 2, scenestategame.cpp:7476-7481)"),
        // the taming miss: the query's kind set to 0
        new("net/RemoteLayer.Taming.cs", "combat.PlayEffectOn(tamingMissEffect, node,", "Ms2.Ui.Hud.DamageNumbers.TamingMissKind",
            "0: the pet-taming miss effect's query sets m_nObject (+0x08) to 0, SetActor on the target (pcbase.cpp:3944-3951, :3992-3999)"),
        // pass-through
        new("net/LiveSession.Skills.cs", "=> remote?.PlayEffect(effect, at, yawRadians, casterKind)", "casterKind", PassThrough),
        new("net/LiveSession.Skills.cs", "=> remote?.PlayEffect(effect, at, rotation, casterKind)", "casterKind", PassThrough),
        new("net/LiveSession.Skills.cs", "=> remote?.SpawnKeptEffect(effect, actor, casterKind)", "casterKind", PassThrough),
        new("net/RemoteLayer.Magics.cs", "RegionFx?.SpawnOn(effect, actor, casterKind, noCull, ownerHidden: ownerHidden, danger: danger, opacityGroup: opacityGroup, ribbon: ribbon)", "casterKind", PassThrough),
        new("net/RemoteLayer.Magics.cs", "RegionFx?.Insert(effect, at, true, 0, casterKind)", "casterKind", PassThrough),
        new("net/RemoteLayer.Magics.cs", "combat.PlayEffectOn(xmlPath, node, casterKind, opacityGroup: opacityGroup)", "casterKind", PassThrough),
        new("net/RemoteLayer.cs", "=> combat.PlayEffect(effect, at, yawRadians, casterKind)", "casterKind", PassThrough),
        new("net/RemoteLayer.cs", "=> combat.PlayEffect(effect, at, rotation, casterKind)", "casterKind", PassThrough),
        new("net/CombatLayer.cs", "=> PlayEffect(xmlPath, at, new Basis(", "casterKind", PassThrough),
        new("net/CombatLayer.cs", "FieldAudio.Instance?.PlayEffectSoundMusic(part, casterKind)", "casterKind", PassThrough),
        new("scripts/world/RegionSkills.cs", "FieldAudio.Instance?.PlayEffectSoundMusic(part, casterKind)", "casterKind",
            "the effect's kind: SpawnOn's, a region skill's owner (RegionSkillObject.OwnerKind, regionskillobject.cpp:103-118), else 0"),
        new("net/RemoteLayer.Magics.cs", "combat.PlayEffectOn(fx.File, NodeOf(fx.ActorId), fx.CasterKind, danger, opacityGroup, fx.OwnerHidden)", "fx.CasterKind",
            "a hit effect's m_nObject (DamageHitEffects.KindOf)"),
        new("net/RemoteLayer.Magics.cs", "combat.PlayEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), ClientBasis(", "fx.CasterKind",
            "a hit effect's m_nObject (DamageHitEffects.KindOf)"),
        new("net/ReplayField.cs", "combat.PlayEffect(id, at, yaw, casterKind)", "casterKind", "ReplayField.CasterKindOf: the recorded PC 1, another 3"),
        // the exp orb (CExpEffectInfo::Create / Finish, getexp.cpp:227-470)
        new("net/LiveSession.ExpOrb.cs", "layer.SpawnEffect = (path, node, kind) => SpawnKeptEffect(path, node, kind)", "kind",
            "the npc's GetObjectKind (5 an npc, 6 a boss; ExpOrbLayer passes WorldService::FUN_141bd19d0 of the dead npc): EFFECT_GET_EXP flying from the npc (CExpEffectInfo::Create @0x141272f20)"),
        new("net/LiveSession.ExpOrb.cs", "int end = SpawnKeptEffect(endPath, player.Visual,", "CasterMyPc",
            "1: EFFECT_GET_EXP_END inserted on the own PC at the orb's arrival, owner kind 1 (CExpEffectInfo::Finish @0x141273680)"),
        // the buddy badge
        new("scripts/world/NpcEmoticons.cs", "e => s.SpawnKeptEffect(e, root, Ms2.Audio.SoundMusicEffectState.CasterSystem)", "Ms2.Audio.SoundMusicEffectState.CasterSystem",
            "0: CGemCharEffect::vfunc_6's wearer effect, the query's m_nObject 0 with the PC its actor (itemgem.cpp:801-805)"),
        // the effect gem
        new("scripts/world/NpcEmoticons.cs", "g => s.SpawnKeptEffect(g, root, Ms2.Audio.SoundMusicEffectState.CasterSystem)", "Ms2.Audio.SoundMusicEffectState.CasterSystem",
            "0: CGemEffect::vfunc_6's effect on the wearer through CEffectService::FUN_1411a49c0, m_nObject 0 with the PC its actor (itemgem.cpp:843-873)"),
        new("net/RemoteLayer.Magics.cs", "RegionFx?.Spawn(effect, new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(at.X, at.Y, at.Z)",
            "RegionSkills.Spawn: CasterSystem",
            "0: CoupleEffectSystem::SpawnEffect's effect at the pair's middle, the request's +8 0 (unit_140b0e5f0_coupleeffectsystem.cpp:214-218)"),
        // the combat sounds: the hit sound takes the record owner's GetObjectKind (worldservice_1.cpp:6304; PlayHitSound
        // effectservice.cpp:1355), an event voice its actor's (PlayEventVoice effectservice.cpp:1381)
        new("net/RemoteLayer.CombatSounds.cs", "audio.PlayHitSound(dot.Attack,", "ownerKind",
            "the owner's GetObjectKind (CombatVoice.ObjectKind: own PC 1, other PC 3, npc 5, boss 6, none 0): a dot's hit sound on an npc (CNpc::vfunc_34, unit_14108e1e0_npcactorandvibrate.cpp:1927-1935)"),
        new("net/RemoteLayer.CombatSounds.cs", "audio.PlayHitSound(hit.Attack,", "ownerKind",
            "the owner's GetObjectKind (CombatVoice.ObjectKind): a PC's cast, dot or splash hit sound (PC::vfunc_33 / 34 / 35, pc.cpp:955-957, :990-998, :1078-1080)"),
        new("net/RemoteLayer.CombatSounds.cs", "CasterMyPc, body.GlobalPosition", "Ms2.Audio.SoundMusicEffectState.CasterMyPc",
            "1: myPC_Dead, its actor the own PC (PC::FUN_141653740, pc.cpp:1173)"),
        new("net/RemoteLayer.CombatSounds.cs", "CasterMyPc, me.GlobalPosition", "Ms2.Audio.SoundMusicEffectState.CasterMyPc",
            "1: otherPC_Kill, its actor the owner, the own PC (PC::FUN_141653740, pc.cpp:1173)"),
        new("net/RemoteLayer.CombatSounds.cs", "CasterOtherPc, o.Visual.GlobalPosition", "Ms2.Audio.SoundMusicEffectState.CasterOtherPc",
            "3: otherPC_Kill, its actor the owner, another PC; the rows are onlyCasterMyPC, so the client plays none (effectservice.cpp:1371)"),
        new("net/NpcLayer.cs", "CasterMyPc, player, player, live.OwnBuffList", "Ms2.Audio.SoundMusicEffectState.CasterMyPc",
            "1: Boss_Kill / Boss_EndKill, played for the own PC (CNpc::vfunc_33, unit_14108e1e0_npcactorandvibrate.cpp:1889-1902)"),
        // the npc talk page voice: CEffectService::PlayVoiceAt plays it with kind 0 (effectservice.cpp:1316); the string
        // overload has no kind, the same as PlayEventAt
        new("scripts/world/NpcTalk.cs", "FieldAudio.Instance?.PlayEventVoice(voice, at, 0, 1, null)", "PlayEventVoice(voice,",
            "0: the voices of the npc talk's page (at the talk npc, or the local player without one), the side popup, the alliance quest dialog and the npc and pet monologues, PlayVoiceAt's kind 0 (uitalkcinematic.cpp:356, :455-469, uisidepopuptalk_1.cpp:140, effectservice.cpp:1316)"),
        new("audio/AmbientSounds.cs", "fa.PlayEventVoice(o.Event, o.At, 0, 1, null)", "PlayEventVoice(o.Event,",
            "0: a placed ambient sound that does not loop, no actor's; the string overload has no kind, as its looping ones have none"),
        new("ui/create/CharacterCreateScene.cs", "a.PlayEventVoice(voice, cam?.GlobalPosition ?? Vector3.Zero, 0, 1, cam)", "PlayEventVoice(voice,",
            "0: the job page's spoken line, PlayVoiceAt's kind 0 (effectservice.cpp:1316)"),
        new("ui/HudScene.RoomTimer.cs", "live?.SpawnKeptEffectAt(name, System.Numerics.Vector3.Zero)", "RegionSkills.Spawn: CasterSystem",
            "0: the timer dialogs' low-time effect, the target's m_nKind set to 0 with no actor (UITimerDialog::vfunc_72, uitimerdialog.cpp:76-80; UITriggerTimerDialog::vfunc_72, uitriggertimerdialog.cpp:90-94; UIPvPObserverDialog::vfunc_72, uipvpobserverdialog.cpp:147-151)"),
        new("net/LiveSession.BuddyBadge.cs", "=> remote?.SpawnKeptEffectAt(effect, at)", "RegionSkills.Spawn: CasterSystem",
            "0: RemoteLayer.SpawnKeptEffectAt, RegionSkills.Spawn with no actor (its callers are rows of this table)"),
        new("scripts/world/NpcEmoticons.cs", "SpawnKeptEffectAt(effect, at)", "RegionSkills.Spawn: CasterSystem",
            "0: CoupleEffectSystem::SpawnEffect's effect at the pair's middle, the request's +8 0 (unit_140b0e5f0_coupleeffectsystem.cpp:214-218)"),
        new("net/LiveSession.CubeSounds.cs", "int id = layer.SpawnKeptEffectAt(effect, at)", "RegionSkills.Spawn: CasterSystem",
            "0: CFunctionCubeObject::vfunc_11's kept state sound at the cube, FUN_1411a49c0 with kind 0 (functioncubeobject.cpp:656-670)"),
        // StateUseFurniture (state 0x29): the kept start effect (vfunc_4, stateusefurnituredata.cpp:194-198) and the end
        // effect inserted once (vfunc_5, :325-331), m_nObject 1 for the own PC and 3 for another (FUN_1417b8560)
        new("net/RemoteLayer.Furniture.cs", "st.ActiveEffectHandle = SpawnKeptEffect(enter.StartEffect, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc)", "CasterOtherPc",
            "3: StateUseFurniture firstEffectStart on another PC (stateusefurnituredata.cpp:196-198)"),
        new("net/RemoteLayer.Furniture.cs", "ReleaseKeptEffect(SpawnKeptEffect(exit.EndEffect, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc)", "CasterOtherPc",
            "3: StateUseFurniture firstEffectEnd on another PC, InsertEffect (stateusefurnituredata.cpp:329-331)"),
        // a ridee's sequence keys (PCBase::TextKeyEvent on the Ridee, pcbase.cpp:1009-1031) carry the rider's kind
        // (Ridee::vfunc_58, ridee.cpp:539-545)
        new("net/LiveSession.Ride.cs", "p.MountEffectKeys.Spawn = path => p.Mount?.Visual is { } mv ? SpawnKeptEffect(path, mv, Ms2.Audio.SoundMusicEffectState.CasterMyPc)", "CasterMyPc",
            "1: an ani_eff_ key of the own mount's sequence, kept at the ridee (pcbase.cpp:1020-1031, ridee.cpp:539-545)"),
        new("net/RemoteLayer.Ride.cs", "ridee.EffectKeys.Insert = fx => ReleaseKeptEffect(SpawnKeptEffect(fx, m.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc)", "CasterOtherPc",
            "3: an effect_ key of another PC's mount sequence, inserted at the ridee (pcbase.cpp:1009-1018, ridee.cpp:539-545)"),
        new("net/RemoteLayer.Ride.cs", "ridee.EffectKeys.Spawn = fx => SpawnKeptEffect(fx, m.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc)", "CasterOtherPc",
            "3: an ani_eff_ key of another PC's mount sequence, kept at the ridee (pcbase.cpp:1020-1031, ridee.cpp:539-545)"),
        new("ui/HudScene.Couple.cs", "me.InsertCoupleEffect = (fx, at) => live.ReleaseKeptEffect(live.SpawnKeptEffectAt(fx, at)", "RegionSkills.Spawn: CasterSystem",
            "0: StateCoupleEmotion::vfunc_24's teleport effect at the warp position, m_nKind 0 (statecoupleemotion.cpp:607-616)"),
        new("net/RemoteLayer.cs", "SpawnEffect = (name, node) => SpawnKeptEffect(name, node, Ms2.Ui.Hud.TamingBarController.EffectKind)", "TamingBarController.EffectKind",
            "0: CPet::UpdateTamingEffects' trap area and max point effects on the pet, m_nKind 0 (unit_140b0f4c0_petactor.cpp:479)"),
    };

    static readonly Regex Entry = new(
        @"(?<![\w.]\s*(void|int|bool)\s)\b(PlayEffect|PlayEffectOn|PlayFieldEffect|SpawnOn|SpawnKeptEffect|SpawnKeptEffectAt|PlayEffectSoundMusic)\(|" +
        @"\b\w+\??\.(PlayHitSound|PlayEventVoice)\(|\b(effects|Fx\??|fx|RegionFx\??)\.(Spawn|Insert)\(|\bMouseClickEffect\.Spawn\(");

    static readonly Regex Declaration = new(@"(public|private|internal|protected|static)[^;=\n]*\b\w+\($");

    [Test]
    public void EveryEffectSiteIsReviewedAndPassesTheClientsKind()
    {
        var game = GameDir();
        var found = new List<(string File, int Line, string Body)>();
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.StartsWith("tests/", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            foreach (Match m in Entry.Matches(text))
            {
                int lineStart = text.LastIndexOf('\n', m.Index) + 1;
                string before = text[lineStart..(m.Index + m.Length)];
                if (before.TrimStart().StartsWith("//", StringComparison.Ordinal) || Declaration.IsMatch(before)) continue;
                found.Add((rel, text[..m.Index].Count(c => c == '\n') + 1, Statement(text, lineStart, m.Index)));
            }
        }

        var problems = new List<string>();
        var used = new HashSet<Site>();
        foreach (var (file, line, body) in found)
        {
            var sites = Reviewed.Where(s => s.File == file && body.Contains(s.Key, StringComparison.Ordinal)).ToList();
            if (sites.Count != 1)
            {
                problems.Add($"game/{file}:{line}: {(sites.Count == 0 ? "an effect site not in the reviewed table" : "matches several table rows")}: {body.Split('\n')[0].Trim()}");
                continue;
            }
            used.Add(sites[0]);
            string kind = sites[0].Kind.StartsWith("RegionSkills.", StringComparison.Ordinal) ? null : sites[0].Kind;
            if (kind != null && !body.Contains(kind, StringComparison.Ordinal))
                problems.Add($"game/{file}:{line}: passes no {kind}");
        }
        foreach (var s in Reviewed.Where(s => !used.Contains(s)))
            problems.Add($"game/{s.File}: the table row \"{s.Key}\" matches no site (removed or changed: update the table)");

        // RegionSkills.Spawn / Insert without a kind are the system's (0) effects: triggers, reactors, the lift markers
        var region = File.ReadAllText(Path.Combine(game, "scripts", "world", "RegionSkills.cs"));
        if (!System.Text.RegularExpressions.Regex.IsMatch(region, @"int casterKind = Ms2\.Audio\.SoundMusicEffectState\.CasterSystem[,)]"))
            problems.Add("game/scripts/world/RegionSkills.cs: Play's kind for Spawn / Insert is not CasterSystem (0)");
        // the tail link and end effect requests write kind 0 (taileffectobject.cpp:179, :254): the PcTails rows pass Kind
        var tails = File.ReadAllText(Path.Combine(game, "net", "PcTails.cs"));
        if (!System.Text.RegularExpressions.Regex.IsMatch(tails, @"public const int Kind = Ms2\.Audio\.SoundMusicEffectState\.CasterSystem;"))
            problems.Add("game/net/PcTails.cs: PcTails.Kind is not CasterSystem (0)");

        TestContext.Out.WriteLine($"{found.Count} effect sites, {Reviewed.Length} reviewed");
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
        Assert.That(found, Has.Count.EqualTo(Reviewed.Length));
    }

    /// <summary>
    /// Every site above reaches one of these entry points, and each runs CreateEffect's view test (effectservice.cpp:287-345)
    /// for the part kinds it plays: a nif part's CNifEffect::vfunc_3 test (nifeffectparam.cpp:757-766) in CombatLayer.Play
    /// (PlayEffect, PlayEffectOn; the hit effects, npc and boss skill effects, the npc regen, the replay) and RegionSkills.Play
    /// (SpawnOn, SpawnKeptEffect, Spawn, Insert; region skills, kept effects, triggers, reactors); a soundEvent part's
    /// (SoundEventOutOfView) in FieldAudio.PlayEffectSound, which both call; a hit sound's and an event voice's
    /// FUN_1411a5110 test (SoundEventVolume, effectservice.cpp:1321) in PlayHitSound, PlaySoundEvent and PlayEventVoice.
    /// soundMusic and light parts are not tested by the client (their effects have no vfunc_8, :337). RegionSkills.Play tests
    /// for every caller with a kind other than 0, SpawnOn's too, not only a region skill's.
    /// </summary>
    [TestCase("net/CombatLayer.cs", "void Play(string xmlPath, Godot.Vector3 at, Basis rotation, int casterKind, Node3D actor, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full, bool ownerHidden = false)", "Skip.PartOutOfView(part, casterKind,")]
    [TestCase("scripts/world/RegionSkills.cs", "List<Node3D> Play(string xml, Xform at, bool keep, int handle,", "skipTable.PartOutOfView(part, casterKind,")]
    [TestCase("scripts/world/RegionSkills.cs", "List<Node3D> Play(string xml, Xform at, bool keep, int handle,", "var skipTable = casterKind != 0 ? Skip : null;")]
    [TestCase("audio/FieldAudio.cs", "public int PlayEffectSound(EffectPart part, EffectOwner owner,", "EffectSkipTable.SoundEventOutOfView(effectSkip, part, owner.Kind,")]
    [TestCase("audio/FieldAudio.cs", "public bool PlayHitSound(", "EffectSkipTable.SoundEventVolume(effectSkip, kind,")]
    [TestCase("audio/FieldAudio.cs", "public bool PlaySoundEvent(", "EffectSkipTable.SoundEventVolume(effectSkip, kind,")]
    [TestCase("audio/FieldAudio.cs", "public string PlayEventVoice(", "EffectSkipTable.SoundEventVolume(effectSkip, objectKind,")]
    [TestCase("audio/FieldAudio.cs", "public bool PlaySoundEventNoPlace(", "EffectSkipTable.SoundEventVolume(null, kind,")]
    public void EveryEffectEntryPointRunsTheClientsViewTest(string file, string signature, string test)
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), file)).Replace("\r\n", "\n");
        int at = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), $"game/{file}: no {signature}");
        int open = text.IndexOf('{', at), depth = 0, end = open;
        for (; end < text.Length; end++)
            if (text[end] == '{') depth++;
            else if (text[end] == '}' && --depth == 0) break;
        Assert.That(text[open..end], Does.Contain(test), $"game/{file}: {signature} runs no view test");
    }

    /// <summary>The statement from its line's start to the close of the call's argument list (comments and strings skipped).</summary>
    static string Statement(string text, int lineStart, int at)
    {
        int open = text.IndexOf('(', at);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { i = text.IndexOf('\n', i); if (i < 0) break; continue; }
            if (c == '"' || c == '\'')
            {
                for (i++; i < text.Length && text[i] != c; i++) if (text[i] == '\\') i++;
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return text[lineStart..(i + 1)];
        }
        return text[lineStart..];
    }

    /// <summary>The no-sequence cast-start effect is the server's SkillUse answer (PlayCastStartEffect, stateskill.cpp:1820-1838,
    /// called only from OnSkillUse / OnSkillSync): the own StartServerOwnCast inserts it for the echo through the gate, the cast
    /// itself inserts nothing, and a remote caster's insert goes through its own gate with the sync passing sync: true.</summary>
    [Test]
    public void TheNoSequenceCastStartEffectInsertsOnTheServersSkillUse()
    {
        string game = GameDir();
        var hud = File.ReadAllText(Path.Combine(game, "ui", "HudScene.Cast.cs")).Replace("\r\n", "\n");
        int at = hud.IndexOf("void StartServerOwnCast(", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThan(0), "StartServerOwnCast not found");
        int end = hud.IndexOf("\n    }\n", at, StringComparison.Ordinal);
        var own = hud[at..end];
        Assert.That(own, Does.Contain("else if (offer == null && ownEchoGate.Take(r.CastId, r.Motion, sync))"),
            "the own SkillUse echo must insert the effect through the gate");
        Assert.That(own, Does.Not.Contain("offer == null && sync)"), "an insert for the sync alone leaves the own echo without its effect");
        Assert.That(hud, Does.Not.Contain("InsertsMotionEffectAtCast"), "the cast itself inserts no no-sequence effect");

        var remote = File.ReadAllText(Path.Combine(game, "net", "RemoteLayer.Casts.cs")).Replace("\r\n", "\n");
        Assert.That(remote, Does.Contain("if (r.CastStartEcho.Take(castUid, motionIndex, sync)) InsertOnRemote(r, motion.MotionEffect, skillId, motion.IgnoreOptimalHideCastEffect);"));
        Assert.That(remote.Split("ownerHidden: !ignoreHide && OptimalHidden(ownerId)").Length - 1, Is.EqualTo(2),
            "a kept and an inserted skill effect are refused while the optimizer hides the PC (effectservice.cpp:249)");
        Assert.That(remote, Does.Contain("castUid: s.CastUid, sync: true);"), "a remote SkillSync inserts every time, as the client does");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
