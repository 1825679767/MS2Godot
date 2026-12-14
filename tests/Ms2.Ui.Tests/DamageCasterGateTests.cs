using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIDamageText's show test with the field's pets and npcs (FUN_141913bd0 @0x141913bd0, uidamagetext.cpp:609-680; the
/// Spawn's bMySummon, :339-342): a pet caster stands for its owner, a friendly npc whose data has attackDamage shows whatever the
/// options say, a dead npc whose corpse is hittable gets none (CNpc::vfunc_111 @0x141090620), a dot needs its attacker in the field.
/// </summary>
public class DamageCasterGateTests
{
    const int Self = 1, Party = 20, Other = 30, Mob = 100, Pet = 900, OthersPet = 901, WildPet = 902, FriendNpc = 700, PlainFriend = 701, Corpse = 800;

    static int PcOf(int id) => id == Party ? 2 : id == Other ? 4 : 0;

    static NpcRow Row(int id, int friendly, bool attackDamage = false, bool corpse = false) =>
        new() { Id = id, Friendly = friendly, AttackDamage = attackDamage, CorpseHitAble = corpse };

    static DamageActors Actors(bool corpseDead = true)
    {
        var rows = new Dictionary<int, NpcRow>
        {
            [FriendNpc] = Row(FriendNpc, 1, attackDamage: true), [PlainFriend] = Row(PlainFriend, 1), [Mob] = Row(Mob, 0),
            [Corpse] = Row(Corpse, 0, corpse: true), [Pet] = Row(Pet, 1, attackDamage: true), [WildPet] = Row(WildPet, 1, attackDamage: true),
        };
        return DamageActors.ForNpcs(id => rows.GetValueOrDefault(id), id => corpseDead && id == Corpse,
            id => id == Pet ? Self : id == OthersPet ? Other : id == WildPet ? 0 : -1);
    }

    static GameOption.Battle Mine() => new() { GiveDamage = 1, TakeDamage = 1 };

    [Test]
    public void APetCasterStandsForItsOwner()
    {
        var o = Mine();
        Assert.That(DamageNumbers.Shows(o, 0, Mob, Pet, Self, PcOf), Is.False, "old: the pet id has no mask, give is mine only");
        Assert.That(DamageNumbers.Shows(o, 0, Mob, Pet, Self, PcOf, Actors()), Is.True, "the own pet's hit is the owner's");
        Assert.That(DamageNumbers.Shows(o, 0, Mob, OthersPet, Self, PcOf, Actors()), Is.False, "another player's pet is that player's: give is mine only");
        o.GiveDamage = 7;
        Assert.That(DamageNumbers.Shows(o, 0, Mob, OthersPet, Self, PcOf, Actors()), Is.True, "another player's pet shows when give is all");
        o.GiveDamage = 3;
        Assert.That(DamageNumbers.Shows(o, 0, Mob, OthersPet, Self, PcOf, Actors()), Is.False, "give mine+party: another player (4) is not shown");
    }

    /// <summary>FindPetById finds a wild pet too (a FieldAddPet with no owner, CPet::GetOwnerId 0): the show test takes its owner 0
    /// as the caster (uidamagetext.cpp:623-625), so it is no caster at all, never the friendly attackDamage npc its row is.</summary>
    [Test]
    public void AWildPetCasterIsNoCaster()
    {
        var off = new GameOption.Battle { GiveDamage = 0, TakeDamage = 0, DisplayMyTakeRecovery = false, DisplayMyGiveRecovery = false, DisplayPartyRecovery = false };
        Assert.That(DamageNumbers.Shows(off, 0, Other, WildPet, Self, PcOf, Actors()), Is.False, "caster 0: the options decide, and they hide it");
        Assert.That(DamageNumbers.Shows(new GameOption.Battle { TakeDamage = 4 }, 0, Other, WildPet, Self, PcOf, Actors()), Is.True, "the take option has the target's bit");
        Assert.That(DamageNumbers.Shows(off, 0, Mob, FriendNpc, Self, PcOf, Actors()), Is.True, "an npc that is no pet keeps its own row");
    }

    [Test]
    public void AFriendlyNpcWithAttackDamageShowsWhateverTheOptionsSay()
    {
        var o = new GameOption.Battle { GiveDamage = 0, TakeDamage = 0, DisplayMyTakeRecovery = false, DisplayMyGiveRecovery = false, DisplayPartyRecovery = false };
        Assert.That(DamageNumbers.Shows(o, 0, Mob, FriendNpc, Self, PcOf), Is.False, "old: nothing asked about the npc");
        Assert.That(DamageNumbers.Shows(o, 0, Mob, FriendNpc, Self, PcOf, Actors()), Is.True);
        Assert.That(DamageNumbers.Shows(o, 6, Self, FriendNpc, Self, PcOf, Actors()), Is.True, "before the recover options");
        Assert.That(DamageNumbers.Shows(o, 0, Mob, PlainFriend, Self, PcOf, Actors()), Is.False, "friendly without attackDamage");
        Assert.That(DamageNumbers.Shows(o, 0, Other, Mob, Self, PcOf, Actors()), Is.False, "attackDamage is not on a hostile npc");
        Assert.That(DamageNumbers.Shows(o, 4, Mob, FriendNpc, Self, PcOf, Actors()), Is.False, "grade 4 never shows");
    }

    [Test]
    public void ADeadNpcWithAHittableCorpseGetsNoNumber()
    {
        var o = new GameOption.Battle();
        Assert.That(DamageNumbers.Shows(o, 0, Corpse, Self, Self, PcOf), Is.True, "old: shown");
        Assert.That(DamageNumbers.Shows(o, 0, Corpse, Self, Self, PcOf, Actors()), Is.False, "dead with hitAble");
        Assert.That(DamageNumbers.Shows(o, 0, Corpse, Self, Self, PcOf, Actors(corpseDead: false)), Is.True, "alive");
        Assert.That(DamageNumbers.Shows(o, 0, Mob, Self, Self, PcOf, Actors()), Is.True, "another npc");
    }

    [Test]
    public void ADotNeedsOnlyTheObjectHitInTheField()
    {
        // OnDotDamage (scenestategame.cpp:5668-5677) tests the second id, the object hit (FUN_141bd1200, the record's
        // m_nCasterId), and FUN_14146bc20 runs that object's vf34_Cast; the attacker (m_nOwnerId) is only the caster
        var d = new SkillDamage { Mode = 3, OwnerId = 10, TargetId = 31, DotHit = new Hit(1, 50) };
        var list = new List<DamageNumber>();
        DamageNumbers.Records(d, list, id => id == 31, DamageNumbersTests.Damage);
        Assert.That(list, Is.EqualTo(new[] { new DamageNumber(31, 50, 1, 10) }), "an attacker gone from the field still numbers");
        list.Clear();
        DamageNumbers.Records(d, list, id => id is 10 or 31, DamageNumbersTests.Damage);
        Assert.That(list, Is.EqualTo(new[] { new DamageNumber(31, 50, 1, 10) }));
        list.Clear();
        DamageNumbers.Records(d, list, id => id == 10, DamageNumbersTests.Damage);
        Assert.That(list, Is.Empty, "the object hit is none: the handler returns");
    }

    [Test]
    public void ACastHitNumbersOnlyATargetThatIsAnObject()
    {
        // FUN_14171cdf0 (scenestategame.cpp:5633) hands a record to the magic service only when FindObjectById finds the
        // target; FUN_14146b440 (magicdata.cpp:2738-2742) also needs it, and runs vf33_Hit at once (bTracked 1)
        var d = new SkillDamage { Mode = 1, OwnerId = 10, SkillId = 100, Level = 1 };
        d.Targets.Add(new HitTarget(31, new[] { new Hit(0, 50) }, default, default));
        d.Targets.Add(new HitTarget(32, new[] { new Hit(0, 60) }, default, default));
        d.Targets.Add(new HitTarget(33, new[] { new Hit(1, 70) }, default, default));
        var list = new List<DamageNumber>();
        DamageNumbers.Records(d, list, id => id is 31 or 33, DamageNumbersTests.Damage);
        Assert.That(list, Is.EqualTo(new[] { new DamageNumber(31, 50, 0, 10), new DamageNumber(33, 70, 1, 10) }),
            "a target the field does not have gives none; the ones after it still do; the caster need not be an object");
    }

    sealed class Inserts : IBuffMotionEffects
    {
        public readonly List<string> Calls = new();
        public int Keep(string effect, int ownerId, int casterId) => 0;
        public void Insert(string effect, int ownerId, int casterId) => Calls.Add($"{effect} on {ownerId}");
        public void Stop(int id) { }
        public bool OwnerShown(int ownerId) => true;
    }

    /// <summary>FUN_14171d820 (scenestategame.cpp:5685-5697): a mode 4 packet plays the invoke effect of the owner's buff of the
    /// packet's buff id, even with no numbers shown; nothing without the owner or for another mode or key.</summary>
    [Test]
    public void AModeFourPacketPlaysTheOwnersBuffInvokeEffect()
    {
        var fx = new Inserts();
        var level = new AdditionalLevelData { Level = 1, InvokeEffect = "invoke.xml" };
        var list = new AdditionalBuffList((id, lv) => id == 60016061 ? level : null) { Effects = fx };
        list.Apply(new BuffPacket(BuffPacket.Add, 5, 2, 5, 0, new BuffState(0, 6000, 60016061, 1, 1, 1), 0));
        var d = new SkillDamage { Mode = 4, OwnerId = 5, TargetId = 6, BuffId = 2, ShowValues = false };
        Func<int, AdditionalBuffList> lists = id => id == 5 ? list : null;
        DamageNumbers.InvokeBuff(d, id => id == 6, lists);
        Assert.That(fx.Calls, Is.Empty, "the owner is none: the handler returns");
        DamageNumbers.InvokeBuff(d, id => id is 5 or 6, lists);
        Assert.That(fx.Calls, Is.EqualTo(new[] { "invoke.xml on 5" }), "numbers hidden, the effect plays");
        fx.Calls.Clear();
        d.BuffId = 3;
        DamageNumbers.InvokeBuff(d, id => id is 5 or 6, lists);
        d.BuffId = 2; d.Mode = 1;
        DamageNumbers.InvokeBuff(d, id => id is 5 or 6, lists);
        Assert.That(fx.Calls, Is.Empty, "another key, another mode");
    }

    /// <summary>FUN_141731190 (scenestategame.cpp:7878-7898): a UiText on the own actor runs the show test, so
    /// DisplayMyTakeRecovery hides its +N; another actor's text is not the own one.</summary>
    [Test]
    public void AUiTextOnTheOwnActorFollowsTheTakeRecoveryOption()
    {
        var on = new GameOption.Battle { DisplayMyTakeRecovery = true };
        var off = new GameOption.Battle { DisplayMyTakeRecovery = false };
        foreach (var (type, grade) in new[] { (4, 5), (7, 6), (0xa, 7) })
        {
            var t = new UiText(9, type, 120);
            Assert.That(t.Grade, Is.EqualTo(grade));
            Assert.That(DamageNumbers.ShowsOwnText(on, t, 9), Is.True, $"type {type}, option on");
            Assert.That(DamageNumbers.ShowsOwnText(off, t, 9), Is.False, $"type {type}, option off");
        }
        Assert.That(DamageNumbers.ShowsOwnText(on, new UiText(9, 4, 1), 8), Is.False, "not the own actor");
        Assert.That(DamageNumbers.ShowsOwnText(on, new UiText(9, 5, 1), 9), Is.False, "a type without a number");
    }
}
