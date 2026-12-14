using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The pet's auto potion (CPet::FUN_140b11180, unit_140b0f4c0_petactor.cpp:656-681): the rule pick (FUN_140b11c20 :807-843), the
/// owner's state test (CPet::CanUseSkill :757-770), the additional test (HasAdditionalSkill :786-805) and the 1 s timer
/// (Unk_IntervalTimer::Check). The rules are the pet option rows: Type = the threshold row, Value = its rate, Enabled = the item.
/// </summary>
[DataFixture]
public class PetAutoPotionTests
{
    static PetOption Rule(float rate, int item) => new(0, rate, item);
    static readonly Func<int, bool> All = _ => true;

    [Test]
    public void PickTakesTheLowestRateAtOrAboveTheHpPercent()
    {
        var rules = new[] { Rule(90, 101), Rule(50, 102), Rule(70, 103) };
        Assert.That(PetAutoPotion.Pick(rules, 40, 100, All), Is.EqualTo(102), "40%: 50 is the lowest rate at or above");
        Assert.That(PetAutoPotion.Pick(rules, 50, 100, All), Is.EqualTo(102), "50%: percent <= rate takes the equal rate");
        Assert.That(PetAutoPotion.Pick(rules, 60, 100, All), Is.EqualTo(103));
        Assert.That(PetAutoPotion.Pick(rules, 85, 100, All), Is.EqualTo(101));
        Assert.That(PetAutoPotion.Pick(rules, 95, 100, All), Is.EqualTo(0), "above every rate: none");
        Assert.That(PetAutoPotion.Pick(rules, 100, 100, All), Is.EqualTo(0), "full hp: none (best starts at 100, rate < best)");
    }

    [Test]
    public void PickSkipsOffRowsZeroItemsUnusableItemsAndNoHp()
    {
        var rules = new[] { Rule(0, 201), Rule(0.5f, 202), Rule(60, 0), Rule(30, 203), Rule(80, 204) };
        Assert.That(PetAutoPotion.Pick(rules, 20, 100, All), Is.EqualTo(203), "rate under 1 (the off row) and item 0 skipped");
        Assert.That(PetAutoPotion.Pick(rules, 20, 100, id => id != 203), Is.EqualTo(204), "an unusable item falls to the next rate");
        Assert.That(PetAutoPotion.Pick(rules, 0, 100, All), Is.EqualTo(0), "no hp: 0");
        Assert.That(PetAutoPotion.Pick(rules, 20, 0, All), Is.EqualTo(0), "no max hp: 0");
        Assert.That(PetAutoPotion.Pick(new[] { Rule(50, 301), Rule(50, 302) }, 10, 100, All), Is.EqualTo(301), "equal rates: the first");
        Assert.That(PetAutoPotion.Pick(Array.Empty<PetOption>(), 10, 100, All), Is.EqualTo(0));
    }

    [Test]
    public void CanUseSkillRefusesStates5And1fAnd12WithASequence()
    {
        Assert.That(PetAutoPotion.CanUseSkill(1, true), Is.True);
        Assert.That(PetAutoPotion.CanUseSkill(5, false), Is.False);
        Assert.That(PetAutoPotion.CanUseSkill(0x1f, false), Is.False);
        Assert.That(PetAutoPotion.CanUseSkill(0x12, true), Is.False);
        Assert.That(PetAutoPotion.CanUseSkill(0x12, false), Is.True);
        Assert.That(PetAutoPotion.CanUseSkill(0x10, true), Is.True);
    }

    [Test]
    public void AdditionalOnReadsOnlyTheFirstRow()
    {
        var rows = new List<(uint, ushort)> { (9001, 1), (9002, 1) };
        Assert.That(PetAutoPotion.HasAdditionalOn(rows, (id, _) => id == 9001), Is.True);
        Assert.That(PetAutoPotion.HasAdditionalOn(rows, (id, _) => id == 9002), Is.False, "only the first row decides");
        Assert.That(PetAutoPotion.HasAdditionalOn(new List<(uint, ushort)> { (0, 1) }, (_, _) => true), Is.False, "id 0: false");
        Assert.That(PetAutoPotion.HasAdditionalOn(new List<(uint, ushort)>(), (_, _) => true), Is.False);
    }

    [Test]
    public void TimerIsDueFirstThenOncePerSecond()
    {
        uint last = 0;
        Assert.That(PetAutoPotion.Due(ref last, 5000), Is.True, "first check");
        Assert.That(PetAutoPotion.Due(ref last, 5999), Is.False);
        Assert.That(PetAutoPotion.Due(ref last, 6000), Is.True);
        Assert.That(last, Is.EqualTo(6000u));
        Assert.That(PetAutoPotion.Due(ref last, 6500), Is.False);
    }

    /// <summary>Every consumable item with a skill (the items the auto-use rows take, ItemAutoUseOptionController's IsConsumable):
    /// its skill level row resolves for the pick's additional test and CanUseSkill, and a lone rule of the item at rate 50 is
    /// picked at 40% hp unless its first additional is on the owner.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryConsumableSkillItemGoesThroughThePick(string variable)
    {
        var packs = TestData.Packs(DataSets.DirOf(variable));
        var tables = GameTables.Shared(packs, "en");
        int consumables = 0, withLevel = 0, withAdditional = 0, withSequence = 0, noLevel1 = 0;
        var bad = new List<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (tables.Items.Get(id) is not { IsConsumable: true, SkillId: > 0 } d) continue;
            consumables++;
            if (tables.Skills.Skills.GetSkillLevelData((uint)d.SkillId, 1) == null) noLevel1++;
            var lv = tables.Skills.Skills.GetSkillLevelData((uint)d.SkillId, d.SkillLevel);
            if (lv == null) continue;
            withLevel++;
            if (lv.HasSequenceName) withSequence++;
            bool addOn = PetAutoPotion.HasAdditionalOn(lv.Additional, (_, _) => true);
            if (addOn) withAdditional++;
            var rules = new[] { Rule(50, id) };
            int off = PetAutoPotion.Pick(rules, 40, 100, _ => !PetAutoPotion.HasAdditionalOn(lv.Additional, (_, _) => false));
            int on = PetAutoPotion.Pick(rules, 40, 100, _ => !addOn);
            if (off != id) bad.Add($"{id}: not picked with no additional on");
            if (on != (addOn ? 0 : id)) bad.Add($"{id}: additional on, picked {on}");
            if (PetAutoPotion.CanUseSkill(0x12, lv.HasSequenceName) == lv.HasSequenceName) bad.Add($"{id}: state 0x12 test");
        }
        TestContext.Progress.WriteLine($"pet auto potion {variable}: {consumables} consumable skill items, {withLevel} with the level row, " +
            $"{withAdditional} with a first additional, {withSequence} with a sequence (refused in state 0x12), {noLevel1} without a level 1 row");
        Assert.That(consumables, Is.GreaterThan(0));
        Assert.That(withLevel, Is.EqualTo(consumables), "every item skill's level row (a missing skillLevel reads 1)");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }

    /// <summary>CPetManager::UseItemById (petmanager.cpp:675-680): the pet bag's item first; the bag's only when that one is
    /// missing or its use gives 0; true when either was used.</summary>
    [Test]
    public void UseTriesThePetBagThenTheBag()
    {
        var pet = Item.Create(new ItemData { Type = 2 }, 1);
        pet.Uid = 1;
        var bag = Item.Create(new ItemData { Type = 2 }, 1);
        bag.Uid = 2;
        var tried = new List<long>();
        Func<long, Func<Item, bool>> usesOnly = ok => i => { tried.Add(i.Uid); return i.Uid == ok; };
        Assert.That(PetAutoPotion.Use(pet, bag, usesOnly(1)), Is.True);
        Assert.That(tried, Is.EqualTo(new long[] { 1 }), "the pet bag's use done: the bag is not tried");
        tried.Clear();
        Assert.That(PetAutoPotion.Use(pet, bag, usesOnly(2)), Is.True);
        Assert.That(tried, Is.EqualTo(new long[] { 1, 2 }), "the pet bag's use gave 0: the bag's");
        tried.Clear();
        Assert.That(PetAutoPotion.Use(null, bag, usesOnly(2)), Is.True);
        Assert.That(tried, Is.EqualTo(new long[] { 2 }));
        tried.Clear();
        Assert.That(PetAutoPotion.Use(pet, null, usesOnly(0)), Is.False, "neither used");
        Assert.That(PetAutoPotion.Use(null, null, usesOnly(0)), Is.False);
    }
}
