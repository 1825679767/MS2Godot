using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The sp cost of a skill under the own buffs, CSkillSystem::FUN_14176b960 (skillslot.cpp:3359-3367): the rate is minus the summed
/// &lt;Consume spRate&gt; (AdditionalCliList GetSpRate, additionalcli_2.cpp:715) plus the rate of the skill option 0x3eb, the flat
/// part the option's count; the cost is (float)(sp - flat) - (float)sp * rate cut to an integer and never below 0. Cost (:3120)
/// compares the sp held with it once <see cref="SlotWorld.TakeBuffs"/> wires the own buffs.
/// </summary>
[DataFixture]
public class SkillSpCostTests
{
    static AdditionalLevelData Level(float spRate = 0f, float hpRate = 0f, bool infinity = false,
                                      uint invokeSkill = 0, uint invokeGroup = 0, int value = 0, float rate = 0f) => new()
    {
        Level = 1, ConsumeSpRate = spRate, ConsumeSpChangeHpRate = hpRate, InfinitySp = infinity,
        InvokeSkillId = invokeSkill, InvokeSkillGroupId = invokeGroup,
        InvokeTypes = invokeSkill != 0 || invokeGroup != 0 ? new[] { 0x3eb } : null,
        InvokeValues = invokeSkill != 0 || invokeGroup != 0 ? new[] { value } : null,
        InvokeRates = invokeSkill != 0 || invokeGroup != 0 ? new[] { rate } : null,
    };

    /// <summary>A list holding <paramref name="lv"/> as effect 900 with <paramref name="overlap"/> stacks, enabled.</summary>
    internal static AdditionalBuffList Held(AdditionalLevelData lv, int overlap = 1, byte enabled = 1)
    {
        var list = new AdditionalBuffList((_, _) => lv);
        list.Add(new BuffPacket(BuffPacket.Add, 5, 1, 7, 0, new BuffState(0, 1000, 900, lv.Level, overlap, enabled), 0));
        Assert.That(list.Find(1), Is.Not.Null, "held");
        return list;
    }

    [Test]
    public void WithoutBuffsTheCostIsTheBaseAndWithoutAnOwnerItIsZero()
    {
        Assert.That(SlotWorld.SpCostOf(null, true, 1, 0, 15), Is.EqualTo(15));
        Assert.That(SlotWorld.SpCostOf(new AdditionalBuffList((_, _) => null), true, 1, 0, 15), Is.EqualTo(15));
        Assert.That(SlotWorld.SpCostOf(Held(Level(spRate: -1f)), false, 1, 0, 15), Is.EqualTo(0), "m_pOwner 0");
    }

    [Test]
    public void TheConsumeSpRateScalesTheCostPerStackAndIsCutToAnInteger()
    {
        Assert.That(SlotWorld.SpCostOf(Held(Level(spRate: -1f)), true, 1, 0, 40), Is.EqualTo(0), "spRate -1: free");
        Assert.That(SlotWorld.SpCostOf(Held(Level(spRate: 0.5f)), true, 1, 0, 15), Is.EqualTo(22), "15 + 7.5 cut to 22");
        Assert.That(SlotWorld.SpCostOf(Held(Level(spRate: -0.25f), overlap: 2), true, 1, 0, 15), Is.EqualTo(7), "two stacks: 15 - 7.5");
        Assert.That(SlotWorld.SpCostOf(Held(Level(spRate: -1f), overlap: 3), true, 1, 0, 15), Is.EqualTo(0), "never below 0");
        Assert.That(SlotWorld.SpCostOf(Held(Level(spRate: -1f), enabled: 0), true, 1, 0, 15), Is.EqualTo(15), "a disabled effect is not summed");
    }

    [Test]
    public void TheSkillOption1003AddsItsRateAndTakesItsCountForItsSkillOrGroupOnly()
    {
        var bySkill = Held(Level(invokeSkill: 70, value: 3, rate: 0.2f));
        Assert.That(SlotWorld.SpCostOf(bySkill, true, 70, 0, 20), Is.EqualTo(13), "(20 - 3) - 20 * 0.2");
        Assert.That(SlotWorld.SpCostOf(bySkill, true, 71, 0, 20), Is.EqualTo(20), "another skill");
        var byGroup = Held(Level(invokeGroup: 8, rate: 0.5f));
        Assert.That(SlotWorld.SpCostOf(byGroup, true, 71, 8, 20), Is.EqualTo(10), "a skill of the group");
        Assert.That(SlotWorld.SpCostOf(byGroup, true, 71, 9, 20), Is.EqualTo(20), "a skill of another group");
    }

    /// <summary>CSkill::GetReducedSp (@gms 0x140c349b0) and FUN_14176b960 (skillslot.cpp:3359) are one formula: the cost is
    /// base - value - base * (rate - spRate), where spRate and the option's rate are fractions, not percents.</summary>
    [Test]
    [GameData]
    public void EveryEffectThatTouchesTheSpCostIsAFraction()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var t = GameTables.Shared(packs, "en");
        int consume = 0, option = 0;
        foreach (var lv in t.Additional.LoadAll().SelectMany(a => a.Levels))
        {
            int i = lv.HasInvokeEffect ? Array.IndexOf(lv.InvokeTypes, 0x3eb) : -1;
            if (lv.ConsumeSpRate == 0f && i < 0) continue;
            float rate = i < 0 ? 0f : lv.InvokeRates.ElementAtOrDefault(i);
            int value = i < 0 ? 0 : lv.InvokeValues.ElementAtOrDefault(i);
            if (lv.ConsumeSpRate != 0f) consume++;
            if (i >= 0) option++;
            string what = $"effect {lv.Parent.Id} level {lv.Level}";
            Assert.That(Math.Abs(lv.ConsumeSpRate), Is.LessThanOrEqualTo(10f), what);
            Assert.That(Math.Abs(rate), Is.LessThanOrEqualTo(10f), what);
            double exact = Math.Max(0, 200 - value - 200 * ((double)rate - lv.ConsumeSpRate));
            Assert.That(SlotWorld.SpCostOf(Held(lv), true, lv.InvokeSkillId, lv.InvokeSkillGroupId, 200), Is.EqualTo(exact).Within(1), what);
        }
        TestContext.Out.WriteLine($"{consume} levels with a Consume spRate, {option} with the sp cost option");
        Assert.That(consume + option, Is.GreaterThan(0));
    }

    static SkillTables Skills() =>
        new(JobTable.Empty, new SkillDataTable(() => new[] { XDocument.Parse(
            "<ms2><skill id=\"801\"><basic mainType=\"1\"><kinds groupIDs=\"8\"/></basic><level value=\"1\" sp=\"20\"/></skill></ms2>") },
            (e, name, _) => e.Elements(name).ToList()));

    [Test]
    public void TakeBuffsMakesTheSlotCostReadTheOwnBuffs()
    {
        var t = Skills();
        var lv = t.GetSkillData(801)?.GetLevelData(1);
        Assert.That(lv?.Sp, Is.EqualTo(20), "the synthetic skill costs 20 sp");
        AdditionalBuffList own = null;
        var w = new SlotWorld { Tables = t, Jobs = new JobSystem(t), Level = 10, Field = new SlotField(), Sp = 10 };
        w.TakeBuffs(() => own);
        Assert.That(CastGate.Cost(w, lv, true), Is.EqualTo(6), "10 sp under 20, no buffs");
        own = Held(Level(spRate: -1f));
        Assert.That(CastGate.Cost(w, lv, true), Is.EqualTo(0), "spRate -1 held: free");
        own = Held(Level(invokeGroup: 8, rate: 0.5f));
        Assert.That(CastGate.Cost(w, lv, true), Is.EqualTo(0), "the group's option halves it to 10");
        w.Sp = 9;
        Assert.That(CastGate.Cost(w, lv, true), Is.EqualTo(6), "9 under 10");
    }

    [Test]
    public void TheListSumsTheConsumeRatesAndTheInfinityMarkOfEnabledEffects()
    {
        var l = Held(Level(spRate: -0.5f, hpRate: 0.25f, infinity: true), overlap: 2);
        Assert.That((l.SpRate, l.SpConsumeChangeHpRate, l.IsInfinitySp), Is.EqualTo((-1f, 0.5f, true)));
        var off = Held(Level(spRate: -0.5f, hpRate: 0.25f, infinity: true), enabled: 0);
        Assert.That((off.SpRate, off.SpConsumeChangeHpRate, off.IsInfinitySp), Is.EqualTo((0f, 0f, false)));
    }
}
