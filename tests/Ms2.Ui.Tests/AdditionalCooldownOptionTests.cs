using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The skill cooldown options of the own buffs (&lt;InvokeEffect&gt; 1001, the rate PC::FUN_1416628b0(0x3e9) reads, and 1002, the
/// flat cut PC::FUN_1416628f0(0x3ea) reads, pc.cpp:2173-2176) on both data sets: the GMS2 files hold both as type 1, which
/// <see cref="AdditionalTable.FromGms2"/> writes as 1001 for a rate and 1002 for a value.
/// </summary>
[DataFixture]
public class AdditionalCooldownOptionTests
{
    static AdditionalLevelData Gms2Level(string invoke) =>
        AdditionalData.Load(AdditionalTable.FromGms2(8, XElement.Parse(
            $"<ms2><level><BasicProperty level=\"1\"/><InvokeEffectProperty skillID=\"100\" {invoke}/></level></ms2>")), _ => true).GetLevel(1);

    [Test]
    public void TheGms2CooldownTypeIsTheRateOptionWithARateAndTheFlatOptionWithAValue()
    {
        var lv = Gms2Level("types=\"1,1,56,3\" values=\"4,0,10,2\" rates=\"0,0.5,0.1,0.2\"");
        Assert.That((lv.InvokeTypes, lv.InvokeValues, lv.InvokeRates),
            Is.EqualTo((new[] { 1002, 1001, 1003, 3 }, new[] { 4, 0, 10, 2 }, new[] { 0f, 0.5f, 0.1f, 0.2f })), "56 stays the sp cost");
        var both = Gms2Level("types=\"1\" values=\"3\" rates=\"0.25\"");
        Assert.That((both.InvokeTypes, both.InvokeValues, both.InvokeRates),
            Is.EqualTo((new[] { 1001, 1002 }, new[] { 0, 3 }, new[] { 0.25f, 0f })), "each reader gets only its part");
        var none = Gms2Level("types=\"1,5\" values=\"0\"");
        Assert.That((none.InvokeTypes, none.InvokeValues, none.InvokeRates),
            Is.EqualTo((new[] { 1002, 5 }, new[] { 0, 0 }, new[] { 0f, 0f })), "short lists read as zeros");

        // the other skill options of FUN_14081d8a0 @gms 0x140476980, with and without a cooldown beside them
        Assert.That(Gms2Level("types=\"2,57\" values=\"0,4\" rates=\"0.1,0\"").InvokeTypes, Is.EqualTo(new[] { 1004, 1005 }));
        Assert.That(Gms2Level("types=\"56, 2,1\" values=\"1,0,4\" rates=\"0,0.1,0\"").InvokeTypes, Is.EqualTo(new[] { 1003, 1004, 1002 }));

        // the own buff list reads the mapped entries as the KMS options
        var list = new AdditionalBuffList((id, _) => id == 7 ? lv : null);
        list.Apply(new BuffPacket(BuffPacket.Add, 5, 11, 5, 0, new BuffState(0, 1000, 7, 1, 1, 1), 0));
        Assert.That(list.SkillInvokeOption(0x3ea, 100, 0, out _), Is.EqualTo(4));
        list.SkillInvokeOption(0x3e9, 100, 0, out float rate);
        Assert.That(rate, Is.EqualTo(0.5f).Within(1e-6f));
    }

    /// <summary>
    /// Every cooldown option of the data set is a rate (1001, no value) or a flat cut (1002, no rate), and no GMS2 type 1 is
    /// left; effect 11100301 (both data sets) cuts skill 11100062 by 4 at every level.
    /// </summary>
    [Test, GameData]
    public void EveryCooldownOptionIsARateOrAFlatCut()
    {
        var table = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Additional;
        int rates = 0, flats = 0, levels = 0;
        foreach (var a in table.LoadAll())
            foreach (var lv in a.Levels)
            {
                if (lv.InvokeTypes == null) continue;
                bool any = false;
                for (int i = 0; i < lv.InvokeTypes.Length; i++)
                {
                    int t = lv.InvokeTypes[i];
                    int v = lv.InvokeValues != null && i < lv.InvokeValues.Length ? lv.InvokeValues[i] : 0;
                    float r = lv.InvokeRates != null && i < lv.InvokeRates.Length ? lv.InvokeRates[i] : 0f;
                    if (DataSets.Name == "gms2") Assert.That(t, Is.Not.EqualTo(1), $"effect {a.Id} level {lv.Level}: a GMS2 type 1 is left");
                    if (t == 1001) { rates++; any = true; Assert.That((v, r > 0f), Is.EqualTo((0, true)), $"effect {a.Id} level {lv.Level} rate"); }
                    if (t == 1002) { flats++; any = true; Assert.That((v > 0, r), Is.EqualTo((true, 0f)), $"effect {a.Id} level {lv.Level} flat cut"); }
                }
                if (any) levels++;
            }
        TestContext.Progress.WriteLine($"cooldown options ({DataSets.Name}): {levels} levels, {rates} rates, {flats} flat cuts");
        Assert.That(flats, Is.GreaterThan(0));
        if (DataSets.Name == "cms2") Assert.That(rates, Is.Zero, "the CMS2 levels have flat cuts only");
        else Assert.That(rates, Is.GreaterThan(0));
        var row = table.GetLevel(11100301, 1);
        Assert.That(row, Is.Not.Null);
        Assert.That((row.InvokeSkillId, row.InvokeTypes, row.InvokeValues), Is.EqualTo((11100062u, new[] { 1002 }, new[] { 4 })));
    }

    /// <summary>
    /// CSkillSystem::FUN_141769410 @gms 0x140c34a70: count - value - count * rate of the own effects' type 57 for the skill, on a
    /// GMS2 row only; the attack then takes that many targets.
    /// </summary>
    [Test]
    public void AnEffectOfType57TakesTargetsOffItsSkillsAttack()
    {
        var flat = Gms2Level("types=\"57\" values=\"4.000000\" rates=\"0.000000\"");
        var rate = Gms2Level("types=\"57\" values=\"0\" rates=\"0.25\"");
        AdditionalBuffList List(AdditionalLevelData lv, int stacks = 1)
        {
            var list = new AdditionalBuffList((_, _) => lv);
            list.Apply(new BuffPacket(BuffPacket.Add, 5, 11, 5, 0, new BuffState(0, 1000, 7, 1, stacks, 1), 0));
            return list;
        }
        var a = new SkillAttackData { Gms2Row = true, TargetCount = 7 };
        Assert.That(SkillHit.TargetCount(a, 100, 0, List(flat)), Is.EqualTo(3));
        Assert.That(SkillHit.TargetCount(a, 101, 0, List(flat)), Is.EqualTo(7), "another skill");
        Assert.That(SkillHit.TargetCount(a, 100, 0, List(rate)), Is.EqualTo(5), "7 - 1.75, cut to a whole number");
        Assert.That(SkillHit.TargetCount(a, 100, 0, null), Is.EqualTo(7));
        Assert.That(SkillHit.TargetCount(new SkillAttackData { TargetCount = 7 }, 100, 0, List(flat)), Is.EqualTo(7), "a KMS row keeps its count");

        var tags = new List<SkillDamageTarget>();
        long serial = 0;
        void Pick(int? count) => SkillHit.PickTargets(a, false, new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, () => 0, () => ++serial, tags, targetCount: count);
        Pick(null);
        Assert.That(tags, Has.Count.EqualTo(7));
        Pick(SkillHit.TargetCount(a, 100, 0, List(flat)));
        Assert.That(tags.Select(t => t.TargetId), Is.EqualTo(new[] { 1, 2, 3 }));
        Pick(SkillHit.TargetCount(a, 100, 0, List(flat, 2)));
        Assert.That(tags, Is.Empty, "less than none is none");
    }

    /// <summary>
    /// The skill options over the whole table: on the GMS2 data no raw 1, 2, 56 or 57 is left (FUN_14081d8a0 @gms 0x140476980),
    /// the damage option 1004 is its most common one, and 90050351 is the one effect with fewer targets; no KMS row has 1005.
    /// </summary>
    [Test, GameData]
    public void EverySkillOptionHasItsNumber()
    {
        var table = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Additional;
        int damage = 0;
        var fewer = new List<uint>();
        foreach (var a in table.LoadAll())
            foreach (var lv in a.Levels)
                foreach (int t in lv.InvokeTypes ?? Array.Empty<int>())
                {
                    if (DataSets.Name == "gms2") Assert.That(t, Is.Not.AnyOf(1, 2, 56, 57), $"effect {a.Id} level {lv.Level}");
                    if (t == 1004) damage++;
                    if (t == AdditionalTable.TargetCountOption) fewer.Add(a.Id);
                }
        TestContext.Out.WriteLine($"{DataSets.Name}: {damage} damage options, fewer targets [{string.Join(",", fewer)}]");
        if (DataSets.Name == "gms2")
        {
            Assert.That(damage, Is.GreaterThan(500));
            Assert.That(fewer, Is.EqualTo(new[] { 90050351u }));
            var lv = table.GetLevel(90050351, 1);
            Assert.That((lv.InvokeSkillId, lv.InvokeValues), Is.EqualTo((10500061u, new[] { 4 })));
        }
        else Assert.That(fewer, Is.Empty);
    }

    /// <summary>InvokeEffectOption::HasAmount (@0x140267120, unit_140267090_gaugestate.cpp:58-61): an amount counts past
    /// std::numeric_limits&lt;float&gt;::epsilon() (FLT_EPSILON, 1.1920929e-7), not past the smallest subnormal: a second
    /// buff with a negative count and an amount of 1e-8 adds nothing.</summary>
    [Test]
    public void ASecondOptionNeedsAnAmountPastFltEpsilon()
    {
        var lv1 = new AdditionalLevelData { InvokeSkillId = 100, InvokeTypes = new[] { 0x3ea }, InvokeValues = new[] { 5 }, InvokeRates = new[] { 0f } };
        var lv2 = new AdditionalLevelData { InvokeSkillId = 100, InvokeTypes = new[] { 0x3ea }, InvokeValues = new[] { -2 }, InvokeRates = new[] { 1e-8f } };
        var lv3 = new AdditionalLevelData { InvokeSkillId = 100, InvokeTypes = new[] { 0x3ea }, InvokeValues = new[] { -1 }, InvokeRates = new[] { 2e-7f } };
        var list = new AdditionalBuffList((id, _) => id == 1 ? lv1 : id == 2 ? lv2 : id == 3 ? lv3 : null);
        list.Apply(new BuffPacket(BuffPacket.Add, 1, 1, 1, 0, new BuffState(0, 1000, 1, 1, 1, 1), 0));
        list.Apply(new BuffPacket(BuffPacket.Add, 1, 2, 1, 0, new BuffState(0, 1000, 2, 1, 1, 1), 0));
        Assert.That(list.SkillInvokeOption(0x3ea, 100, 0, out _), Is.EqualTo(5), "1e-8 is not past FLT_EPSILON");
        list.Apply(new BuffPacket(BuffPacket.Add, 1, 3, 1, 0, new BuffState(0, 1000, 3, 1, 1, 1), 0));
        Assert.That(list.SkillInvokeOption(0x3ea, 100, 0, out _), Is.EqualTo(4), "2e-7 is");
    }
}
