using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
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
    /// The cause of the doubled ride sound (#236): the client plays a level's motion effect without a sequence in
    /// PlayCastStartEffect (stateskill.cpp:1820-1838), called only from the server's SkillUse handler (pcbase.cpp:2888,
    /// scenestategame.cpp:3341 / :3392), so a cast sends a SkillUse for it to come back. Every level of the data set that has
    /// no sequence and carries an effect: a state skill (the ride item's Eff_Item_Ride_Use, kind 0x26) sends the state packet
    /// or none (<see cref="SkillCast.Use"/>), never the mode 0 skill use, so no SkillUse answers it and the effect plays once,
    /// from the ride-on; a plain skill sends the skill use, whose echo inserts its effect (HudScene.StartServerOwnCast).
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void OnlyACastThatSendsASkillUseGetsItsNoSequenceMotionEffect(string variable)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var skills = GameTables.Shared(packs, "en").Skills.Skills;
        var motions = Ms2.Formats.World.SkillTable.For(packs);
        int levels = 0, state = 0, plain = 0;
        var byKind = new SortedDictionary<int, int>();
        var bad = new List<string>();
        foreach (var s in skills.Values.OrderBy(v => v.Id))
        foreach (var lv in s.Levels)
        {
            levels++;
            var r = SkillCast.FromServer(s, (short)lv.Level, 1, 0, Vector3.Zero, Vector3.UnitY, 0, 1, 0);
            if (r == null || s.IsEmotion || lv.HasSequenceName
                || motions.Motion((int)s.Id, lv.Level, 0)?.MotionEffect is not { Length: > 0 } fx) continue;
            var sent = SkillCast.Use(r, 100, 100, false);
            if (s.ActionKind != 0)
            {
                state++;
                byKind[s.ActionKind] = byKind.GetValueOrDefault(s.ActionKind) + 1;
                if (sent is SkillCastRequest) bad.Add($"{s.Id} level {lv.Level}: state skill {s.ActionKind:x} sends a SkillUse ({fx})");
            }
            else
            {
                plain++;
                if (sent is not SkillCastRequest) bad.Add($"{s.Id} level {lv.Level}: plain skill sends no SkillUse, its effect would never play");
            }
        }
        TestContext.WriteLine($"{variable}: levels {levels}, no-sequence levels with an effect: state skills {state} "
            + $"({string.Join(", ", byKind.Select(k => $"{k.Key:x} {k.Value}"))}), plain skills {plain}");
        Assert.That(state, Is.GreaterThan(0), "the data holds a state skill with a cast effect (the ride item)");
        Assert.That(plain, Is.GreaterThan(1000));
        Assert.That(byKind.Keys, Is.EqualTo(new[] { SkillCast.SummonState }), "the ride / pet item is the one state kind with such an effect");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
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
