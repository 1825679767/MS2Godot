using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The state-skill kind (SkillData.ActionKind, FUN_1407e9bd0 on the KMS main type) of every skill row. The GMS2 per-skill files
/// have no main type, so their kind comes from &lt;kinds state&gt;. The sweep reads both data sets and compares every id they
/// share (the KMS value is the reference); a GMS2 row's kind that differs is a failure, and the rows with a kind are listed.
/// </summary>
[DataFixture]
public class SkillActionKindSweepTests
{
    static SkillDataTable Table(string dir)
    {
        var packs = TestData.Packs(dir);
        return GameTables.Shared(packs, "en").Skills.Skills;
    }

    [Test, GameData("kms")]
    public void EveryGms2KindMatchesTheKmsKindOfTheSameSkill()
    {
        var gms = Table(DataSets.DirOf("MS2_GMS2_DATA"));
        var kms = Table(RcGap.KmsData());
        int rows = 0, withKind = 0, shared = 0;
        var mismatches = new List<string>();
        var listing = new List<string>();
        foreach (var g in gms.Values.OrderBy(v => v.Id))
        {
            rows++;
            var k = kms.GetSkillData(g.Id);
            if (k != null) shared++;
            if (g.ActionKind != 0)
            {
                withKind++;
                listing.Add($"{g.Id}: GMS2 {g.ActionKind:x} (main type {g.MainType}), KMS {(k == null ? "-" : k.ActionKind.ToString("x"))}");
            }
            if (k != null && k.ActionKind != g.ActionKind)
                mismatches.Add($"{g.Id}: GMS2 {g.ActionKind:x}, KMS {k.ActionKind:x}");
        }
        TestContext.WriteLine($"GMS2 rows {rows}, shared with KMS {shared}, rows with a kind {withKind}, mismatches {mismatches.Count}");
        foreach (var l in listing) TestContext.WriteLine("  " + l);
        Assert.That(shared, Is.GreaterThan(5000), "the two sets share their skills");
        Assert.That(withKind, Is.GreaterThan(100));
        Assert.That(mismatches, Is.Empty, string.Join("\n", mismatches.Take(40)));
    }

    /// <summary>
    /// UseStateSkill's state entry (stateskill.cpp:2053-2071) on every kind the data has: 0x1c, 0x1d and 0x1e enter their
    /// states (the HUD's StartSwimDash, StartClimbSkill, StartGlide), 0x26 takes the ride / pet item and no state (:2009-2021).
    /// The one 0x20 row (the hold, 20000031) no job grants, so no slot holds it: the hold is entered by the hold action
    /// (HoldAction, StateHoldData) and a bare StateSkillData would leave StateHold at once (stateholddata.cpp:165-169).
    /// </summary>
    [Test, GameData("kms")]
    public void EveryStateSkillKindIsEnteredOrNeverGranted()
    {
        foreach (var (dir, name) in new[] { (RcGap.KmsData(), "KMS"), (DataSets.DirOf("MS2_GMS2_DATA"), "GMS2") })
        {
            var t = GameTables.Shared(TestData.Packs(dir), "en").Skills;
            var byKind = t.Skills.Values.Where(v => v.ActionKind != 0).GroupBy(v => v.ActionKind)
                .ToDictionary(g => g.Key, g => g.Select(v => v.Id).OrderBy(i => i).ToList());
            TestContext.WriteLine($"{name}: " + string.Join(", ", byKind.OrderBy(k => k.Key).Select(k => $"{k.Key:x} {k.Value.Count}")));
            Assert.That(byKind.Keys, Is.SubsetOf(new[] { SkillCast.SwimDashState, SkillCast.ClimbState, SkillCast.GlideState,
                SkillCast.HoldState, SkillCast.SummonState }), name);
            Assert.That(byKind[SkillCast.HoldState], Is.EqualTo(new uint[] { 20000031 }), name + ": the hold's one row");
            Assert.That(t.Jobs.GetJobGroupBySkill(20000031), Is.EqualTo(0), name + ": no job grants the hold");
            Assert.That(t.Jobs.GetJobGroupBySkill(10200001u), Is.Not.EqualTo(0), name + ": the job table is read (a knight skill)");
            Assert.That(t.Skills.GetSkillData(20000031).IsItemKind, Is.False, name + ": no item carries the hold");
        }
    }

    /// <summary>
    /// The own cast's motion effect at the cast (PlayCastStartEffect, stateskill.cpp:1820-1838, run only by the server's SkillUse
    /// handler): a level without a sequence that carries an effect plays it for a plain skill, never for a skill naming a player
    /// state. Every row and level of both data sets: the ride item skill 80000001's Eff_Item_Ride_Use (the ride sound) is the
    /// issue's case; a second play at the cast start made the mount sound twice.
    /// </summary>
    [Test, GameData("kms")]
    public void NoStateSkillPlaysItsMotionEffectAtTheCast()
    {
        foreach (var (dir, name) in new[] { (RcGap.KmsData(), "KMS"), (DataSets.DirOf("MS2_GMS2_DATA"), "GMS2") })
        {
            var packs = TestData.Packs(dir);
            var skills = GameTables.Shared(packs, "en").Skills.Skills;
            var motions = Ms2.Formats.World.SkillTable.For(packs);
            int levels = 0, noSeqEffectState = 0, noSeqEffectPlain = 0, wronglyInserted = 0, wronglyKept = 0;
            var byKind = new SortedDictionary<int, int>();
            var listing = new List<string>();
            foreach (var s in skills.Values.OrderBy(v => v.Id))
            foreach (var lv in s.Levels)
            {
                levels++;
                var r = SkillCast.FromServer(s, (short)lv.Level, 1, 0, Vector3.Zero, Vector3.UnitY, 0, 1, 0);
                if (r == null || r.Skill.IsEmotion) continue;
                if (lv.HasSequenceName || motions.Motion((int)s.Id, lv.Level, 0)?.MotionEffect is not { Length: > 0 }) continue;
                bool inserts = SkillCast.InsertsMotionEffectAtCast(r);
                if (s.ActionKind != 0)
                {
                    noSeqEffectState++;
                    byKind[s.ActionKind] = byKind.GetValueOrDefault(s.ActionKind) + 1;
                    listing.Add($"{s.Id} level {lv.Level}: kind {s.ActionKind:x}, {motions.Motion((int)s.Id, lv.Level, 0).MotionEffect}");
                    if (inserts) wronglyInserted++;
                }
                else
                {
                    noSeqEffectPlain++;
                    if (!inserts) wronglyKept++;
                }
            }
            TestContext.WriteLine($"{name}: levels {levels}, no-sequence levels with an effect: state skills {noSeqEffectState} "
                + $"({string.Join(", ", byKind.Select(k => $"{k.Key:x} {k.Value}"))}), plain skills {noSeqEffectPlain}");
            foreach (var l in listing) TestContext.WriteLine("  " + l);
            Assert.That(noSeqEffectState, Is.GreaterThan(0), name + ": the data holds a state skill with a cast effect (the ride item)");
            Assert.That(wronglyInserted, Is.Zero, name + ": a state skill's effect is never inserted at the cast");
            Assert.That(wronglyKept, Is.Zero, name + ": a plain skill's effect still is");
        }
    }

    /// <summary>The five rows of the review: the swim dash is the only (type 0, subType 6) row that dashes.</summary>
    [Test, GameData("gms2")]
    public void OnlyTheSwimDashRowIsTheSwimDash()
    {
        var gms = Table(RcGap.Data("MS2_GMS2_DATA"));
        Assert.That(new uint[] { 20000001, 20000011, 20000031, 19900061, 99910243 }.Select(id => gms.GetSkillData(id).ActionKind),
            Is.EqualTo(new[] { 0x1c, 0x1d, 0x20, 0, 0 }));
        Assert.That(gms.Values.Count(v => v.ActionKind == SkillCast.SwimDashState), Is.EqualTo(1));
    }
}
