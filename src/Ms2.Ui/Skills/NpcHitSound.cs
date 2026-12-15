using Ms2.Formats.World;

namespace Ms2.Ui.Skills;

/// <summary>
/// What a damage record's owner id finds in the field (WorldService::FUN_141bd1200, FindObjectById + DynamicCast&lt;PCBase&gt;):
/// nothing, an npc, a PC, a pet of another PC or none (<see cref="Pet"/>), a pet of the own PC (<see cref="OwnPet"/>), a ridee
/// whose rider is not the own PC (<see cref="Ridee"/>) or the own PC's ridee (<see cref="OwnRidee"/>).
/// </summary>
public enum HitOwner { None, Npc, Pc, Pet, OwnPet, Ridee, OwnRidee }

/// <summary>
/// The inputs of the hit sound an npc plays for a damage record: CEffectService::PlayHitSound(GetAttackMaterial(),
/// m_nDefenceMaterial, relation, position, volume) in CNpc::vfunc_33 (unit_14108e1e0_npcactorandvibrate.cpp:1875-1880)
/// and vfunc_35 (:1979-1982).
/// </summary>
public static class NpcHitSound
{
    /// <summary>
    /// The owner's object kind (WorldService::FUN_141bd19d0, worldservice_1.cpp:6296, GetObjectKind :6304;
    /// <see cref="CombatVoice.ObjectKind"/>): 0 when the id finds nothing, 1 for the own PC, 3 for another PC, 5 for an npc
    /// and 6 for a boss npc (CNpc::vfunc_58, unit_14108e1e0_npcactorandvibrate.cpp:655), 2 for a pet of the own PC and 4 for
    /// any other pet (CPet::vfunc_58, unit_140b0f4c0_petactor.cpp:375-381), a ridee's rider's kind (Ridee::vfunc_58,
    /// ridee.cpp:539-545).
    /// </summary>
    public static int Relation(HitOwner owner, bool byLocalPlayer, bool ownerBoss = false) =>
        CombatVoice.ObjectKind(owner, byLocalPlayer, ownerBoss);

    /// <summary>
    /// CDamageRecord::GetAttackMaterial (@0x14175ad50, skillrecord.cpp:580): 1 when the owner is not in the field; an npc's
    /// is its attack's attackMaterial; a PC's is its attack's when not 0, else the material of its weapon item
    /// (CEquipment::FUN_1411e1860(5, 6, 0), the item data's m_nAttackMaterial; 0 left as it is without a weapon item).
    /// <paramref name="ownerWeapon"/> is that weapon material, -1 when it is not known here (an owner that is no PC).
    /// -1 when it cannot be told: no attack row, or a PC's attack of material 0 without a known weapon.
    /// A pet is a CNpc (CPet : CNpc, cpet.h:13), so the DynamicCast&lt;CNpc&gt; at :589 takes its attack's material as an npc's;
    /// a ridee is a PCBase that is neither (Ridee, ridee.h:39): both casts fail and the attack's material stays, 0 included.
    /// </summary>
    public static int AttackMaterial(HitOwner owner, SkillAttackDamage attack, int ownerWeapon = -1)
    {
        if (owner == HitOwner.None) return 1;
        if (attack == null) return -1;
        int material = attack.AttackMaterial;
        if (owner != HitOwner.Pc || material != 0) return material;
        return ownerWeapon >= 0 ? ownerWeapon : -1;
    }

    /// <summary>
    /// What a damage record's owner id finds (WorldService::FUN_141bd1200 over the field's objects): a PC (<paramref name="pc"/>),
    /// an npc or pet (<paramref name="npc"/>; <paramref name="petOwner"/> is the pet's owner object id, 0 for none, -1 when the
    /// npc is no pet), else a ridee, registered under its ride action's object id (PCBase::vfunc_120 makes it with
    /// spAction-&gt;m_n20, pcbase.cpp:3308, Ridee::FUN_1417043a0 SetObjectId ridee.cpp:426, OnObjectCreated :3321;
    /// <paramref name="rider"/> is its rider's object id, -1 when no ridee has the id), else nothing.
    /// </summary>
    public static HitOwner Owner(bool pc, bool npc, int petOwner, int rider, int selfObjectId)
    {
        if (pc) return HitOwner.Pc;
        if (npc)
            return petOwner < 0 ? HitOwner.Npc : petOwner != 0 && petOwner == selfObjectId ? HitOwner.OwnPet : HitOwner.Pet;
        if (rider < 0) return HitOwner.None;
        return rider != 0 && rider == selfObjectId ? HitOwner.OwnRidee : HitOwner.Ridee;
    }

    /// <summary>
    /// The attack a damage record's GetAttackData() reads for its material: a cast's (mode 1) by the packet's skill, level,
    /// motion and attack; a region skill's (mode 5) by its region object's skill and level (CRegionSkillObject m_spSkill,
    /// <paramref name="region"/>), motion 0 and the packet's attack (OnRegionSkillDamage, scenestategame.cpp:7783-7785),
    /// none when the region is unknown; a splash's (mode 6) by the packet's skill and level, motion 0 and attack 0
    /// (CSplashDamageRecord::Init(id, 0, uid, skill, level, 0, 0), OnSplashDamage :5743; its owner 0 still gives material 1,
    /// <see cref="AttackMaterial"/>, while its invoke effects and vibrate ratio are the attack's); none for a dot, whose
    /// sound comes from its buff level's material (CombatVoice.NpcDotSound, RemoteLayer.PlayRecordSounds).
    /// </summary>
    public static SkillAttackDamage RecordAttack(Ms2.Net.Packets.SkillDamage d, System.Func<int, (int Skill, short Level)?> region,
        System.Func<int, int, int, int, SkillAttackDamage> attackOf)
    {
        switch (d.Mode)
        {
            case 1: return attackOf(d.SkillId, d.Level, d.Motion, d.AttackPoint);
            case 5: return region?.Invoke(d.RegionId) is { } r ? attackOf(r.Skill, r.Level, 0, d.AttackPoint) : null;
            case 6: return attackOf(d.SkillId, d.Level, 0, 0);
            default: return null;
        }
    }

    /// <summary>
    /// The volume: VolumeMyPcToNpc (1 by default, constantsblocks.cpp:787) for relation 1 or 2, else VolumePcToNpc (0.5,
    /// :790). VolumeOtherPc for relation 3 is applied later by CEffectService::FUN_1411a5110 (effectservice.cpp:1336), in
    /// FieldAudio.PlayHitSound.
    /// </summary>
    public static float Volume(int relation, ClientConstants constants)
    {
        return relation is 1 or 2 ? Float(constants, "VolumeMyPcToNpc", 1f) : Float(constants, "VolumePcToNpc", 0.5f);
    }

    static float Float(ClientConstants c, string key, float def) => c?.Float(key, def) ?? def;
}
