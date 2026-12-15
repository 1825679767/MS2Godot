using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The inputs of an npc's hit sound: CDamageRecord::GetAttackMaterial, the owner's object kind and the volume.</summary>
public class NpcHitSoundTests
{
    static SkillAttackDamage Attack(int material) => new() { AttackMaterial = material };

    [Test]
    public void TheAttackMaterialFollowsTheOwner()
    {
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.None, null), Is.EqualTo(1), "no owner: 1, the attack unread");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.None, Attack(7)), Is.EqualTo(1));
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Npc, Attack(0)), Is.EqualTo(0), "an npc's is its attack's, 0 too");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Npc, Attack(7)), Is.EqualTo(7));
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Pc, Attack(7)), Is.EqualTo(7));
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Pc, Attack(0)), Is.EqualTo(-1), "a PC's 0 goes to its weapon");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Npc, null), Is.EqualTo(-1));
    }

    [Test]
    public void APcsAttackOfMaterialZeroTakesItsWeaponsMaterial()
    {
        // CDamageRecord::GetAttackMaterial (skillrecord.cpp:593-595): a PC's 0 is its weapon item's m_nAttackMaterial
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Pc, Attack(0), 4), Is.EqualTo(4));
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Pc, Attack(0), 0), Is.EqualTo(0), "no weapon item leaves the 0");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Pc, Attack(7), 4), Is.EqualTo(7), "its own attack's material wins");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Npc, Attack(0), 4), Is.EqualTo(0), "an npc has no weapon");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.None, Attack(0), 4), Is.EqualTo(1));
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.Pc, null, 4), Is.EqualTo(-1), "no attack row, nothing to say");
    }

    [Test]
    public void APetOrRideeOwnerTakesItsAttacksMaterialAndItsOwnKind()
    {
        // FUN_141bd1200's object: a pet is an npc with an owner, a ridee is found by its ride action's object id
        Assert.That(NpcHitSound.Owner(false, true, -1, -1, 9), Is.EqualTo(HitOwner.Npc));
        Assert.That(NpcHitSound.Owner(false, true, 9, -1, 9), Is.EqualTo(HitOwner.OwnPet), "a pet of the own PC");
        Assert.That(NpcHitSound.Owner(false, true, 12, -1, 9), Is.EqualTo(HitOwner.Pet), "another PC's pet");
        Assert.That(NpcHitSound.Owner(false, true, 0, -1, 0), Is.EqualTo(HitOwner.Pet), "a pet without an owner is no own pet");
        Assert.That(NpcHitSound.Owner(false, false, -1, 9, 9), Is.EqualTo(HitOwner.OwnRidee), "the own PC's ridee");
        Assert.That(NpcHitSound.Owner(false, false, -1, 12, 9), Is.EqualTo(HitOwner.Ridee), "another PC's ridee");
        Assert.That(NpcHitSound.Owner(false, false, -1, -1, 9), Is.EqualTo(HitOwner.None));
        Assert.That(NpcHitSound.Owner(true, false, -1, 9, 9), Is.EqualTo(HitOwner.Pc));
        // CPet::vfunc_58 (petactor.cpp:375-381) and Ridee::vfunc_58 (ridee.cpp:539-545)
        Assert.That(NpcHitSound.Relation(HitOwner.OwnPet, false), Is.EqualTo(2));
        Assert.That(NpcHitSound.Relation(HitOwner.Pet, false), Is.EqualTo(4));
        Assert.That(NpcHitSound.Relation(HitOwner.OwnRidee, false), Is.EqualTo(1));
        Assert.That(NpcHitSound.Relation(HitOwner.Ridee, false), Is.EqualTo(3));
        // GetAttackMaterial (skillrecord.cpp:589-602): a pet is a CNpc, a ridee neither cast: the attack's, 0 kept, no weapon
        foreach (var o in new[] { HitOwner.Pet, HitOwner.OwnPet, HitOwner.Ridee, HitOwner.OwnRidee })
        {
            Assert.That(NpcHitSound.AttackMaterial(o, Attack(7), 4), Is.EqualTo(7), o.ToString());
            Assert.That(NpcHitSound.AttackMaterial(o, Attack(0), 4), Is.EqualTo(0), o + ": no weapon fallback");
        }
        // vfunc_33 (:1876): VolumeMyPcToNpc for kinds 1 and 2, VolumePcToNpc for 4
        Assert.That(NpcHitSound.Volume(NpcHitSound.Relation(HitOwner.OwnPet, false), null), Is.EqualTo(1f));
        Assert.That(NpcHitSound.Volume(NpcHitSound.Relation(HitOwner.Pet, false), null), Is.EqualTo(0.5f));
    }

    [Test]
    public void ARegionSkillsRecordTakesItsRegionsAttack()
    {
        (int, int, int, int) asked = default;
        SkillAttackDamage AttackOf(int s, int l, int m, int a) { asked = (s, l, m, a); return Attack(9); }
        (int Skill, short Level)? Region(int id) => id == 40 ? (10500001, 3) : null;
        var region = new Ms2.Net.Packets.SkillDamage { Mode = 5, OwnerId = 7, RegionId = 40, AttackPoint = 2 };
        Assert.That(NpcHitSound.RecordAttack(region, Region, AttackOf)?.AttackMaterial, Is.EqualTo(9), "mode 5: the region's attack");
        Assert.That(asked, Is.EqualTo((10500001, 3, 0, 2)), "the region's skill and level, motion 0, the packet's attack");
        region.RegionId = 41;
        Assert.That(NpcHitSound.RecordAttack(region, Region, AttackOf), Is.Null, "an unknown region: none");
        var cast = new Ms2.Net.Packets.SkillDamage { Mode = 1, SkillId = 10100161, Level = 2, Motion = 1, AttackPoint = 3 };
        Assert.That(NpcHitSound.RecordAttack(cast, Region, AttackOf), Is.Not.Null);
        Assert.That(asked, Is.EqualTo((10100161, 2, 1, 3)), "mode 1: the packet's skill, level, motion and attack");
        var splash = new Ms2.Net.Packets.SkillDamage { Mode = 6, SkillId = 10200041, Level = 4, Motion = 2, AttackPoint = 1 };
        Assert.That(NpcHitSound.RecordAttack(splash, Region, AttackOf), Is.Not.Null, "mode 6: CSplashDamageRecord's attack");
        Assert.That(asked, Is.EqualTo((10200041, 4, 0, 0)), "mode 6: the packet's skill and level, motion 0, attack 0");
        Assert.That(NpcHitSound.AttackMaterial(HitOwner.None, NpcHitSound.RecordAttack(splash, Region, AttackOf)), Is.EqualTo(1),
            "mode 6's owner 0 still gives material 1");
        Assert.That(NpcHitSound.RecordAttack(new Ms2.Net.Packets.SkillDamage { Mode = 3, SkillId = 1 }, Region, AttackOf), Is.Null, "a dot: none");
    }

    [Test]
    public void HitRecordGateRunsTheHitWithoutDamageButNotTheDamagePart()
    {
        var hurt = new SkillAttackDamage { Value = 10 };
        var noDamage = new SkillAttackDamage();
        // FUN_14146b440 returns on a cast record with no hits; FUN_14146bc20 / bc80 call vf34 / vf35 with none too
        Assert.That(HitRecordGate.Runs(1, 0), Is.False, "a cast with no hits: no vfunc_33");
        Assert.That(HitRecordGate.Runs(1, 1), Is.True);
        Assert.That(HitRecordGate.Runs(5, 0), Is.True, "a region record with no hits still runs vfunc_35");
        Assert.That(HitRecordGate.Runs(6, 0), Is.True, "a splash record with no hits still runs vfunc_35");
        Assert.That(HitRecordGate.Runs(3, 1), Is.True);
        // FUN_141671c20 / OnSplashDamageRecord: HasDamage and a hit before vfunc_112; OnDotDamageRecord has neither test
        Assert.That(HitRecordGate.Damages(1, noDamage, 1), Is.False, "no HasDamage: the hit runs, its damage part does not");
        Assert.That(HitRecordGate.Damages(1, hurt, 1), Is.True);
        Assert.That(HitRecordGate.Damages(5, hurt, 0), Is.False, "no hits: no vfunc_112");
        Assert.That(HitRecordGate.Damages(6, noDamage, 2), Is.False, "mode 6 tests its attack's HasDamage too");
        Assert.That(HitRecordGate.Damages(6, null, 2), Is.False, "no attack row: nothing to test");
        Assert.That(HitRecordGate.Damages(3, null, 1), Is.True, "a dot has no such gate");
    }

    [Test]
    public void HitRecordGateBuildsTheRecordWhenTheSkillHasTheLevel()
    {
        bool HasLevel(int s, int l) => s == 10200041 && l == 4;
        (int Skill, short Level)? Region(int id) => id == 40 ? (10200041, 4) : id == 41 ? (10200041, 5) : null;
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 1, SkillId = 10200041, Level = 4 }, Region, HasLevel), Is.True);
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 1, SkillId = 10200041, Level = 5 }, Region, HasLevel), Is.False,
            "CDamageRecord::Init fails: the handler returns");
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 6, SkillId = 10200041, Level = 4 }, Region, HasLevel), Is.True);
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 5, RegionId = 40 }, Region, HasLevel), Is.True);
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 5, RegionId = 41 }, Region, HasLevel), Is.False, "the region's level is missing");
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 5, RegionId = 42 }, Region, HasLevel), Is.False, "no region object");
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 3 }, Region, HasLevel), Is.True, "a dot reads no table");
        Assert.That(HitRecordGate.Built(new Ms2.Net.Packets.SkillDamage { Mode = 4 }, Region, HasLevel), Is.False, "no record for mode 4");
    }

    [Test]
    public void TheRelationIsTheOwnersObjectKind()
    {
        Assert.That(NpcHitSound.Relation(HitOwner.None, false), Is.EqualTo(0));
        Assert.That(NpcHitSound.Relation(HitOwner.Pc, true), Is.EqualTo(1));
        Assert.That(NpcHitSound.Relation(HitOwner.Pc, false), Is.EqualTo(3));
        Assert.That(NpcHitSound.Relation(HitOwner.Npc, false), Is.EqualTo(5), "CNpc::vfunc_58: an npc is 5, not another PC's 3");
        Assert.That(NpcHitSound.Relation(HitOwner.Npc, false, ownerBoss: true), Is.EqualTo(6));
    }

    [Test]
    public void TheVolumeTakesTheConstantsOfTheRelation()
    {
        Assert.That(NpcHitSound.Volume(1, null), Is.EqualTo(1f));
        Assert.That(NpcHitSound.Volume(0, null), Is.EqualTo(0.5f));
        Assert.That(NpcHitSound.Volume(3, null), Is.EqualTo(0.5f), "another's: VolumePcToNpc, VolumeOtherPc comes later");
        var c = new ClientConstants(new Dictionary<string, string> { ["VolumeMyPcToNpc"] = "0.8", ["VolumePcToNpc"] = "0.25", ["VolumeOtherPc"] = "0.5" });
        Assert.That(NpcHitSound.Volume(2, c), Is.EqualTo(0.8f));
        Assert.That(NpcHitSound.Volume(0, c), Is.EqualTo(0.25f));
        Assert.That(NpcHitSound.Volume(3, c), Is.EqualTo(0.25f));
    }
}
