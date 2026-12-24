using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// StateSkill::GetMotionSpeedScale @0x1417ec0d0 (stateskill.cpp:1241-1256): a skill state plays its motion at the owner's
/// CLua::CalcPcAsiR of its attack speed (calc_pc_asiR: clip_value(attackSpeed / 100, 0.1, 1.5) * sequenceSpeed), a move
/// type 3 motion at its sequence speed. The speed sets the sequence's play rate (FUN_1417f0940, :2248), so the text keys,
/// the combo windows and the swing cancel come sooner at a higher attack speed; the hidden cooldown and the combo window of
/// the cast's cooldown (MyPC::FUN_141525ff0, mypc.cpp:2550, :2565) and the loop's repeat time (:907) divide by it. Before,
/// every cast played at its sequence speed whatever the stat.
/// </summary>
[DataFixture]
public class SkillMotionSpeedTests
{
    [Test]
    public void TheAttackSpeedScalesTheSequenceSpeedWithinATenthAndOneAndAHalf()
    {
        Assert.That(AttackSpeedRate.Pc(100, 0.9f), Is.EqualTo(0.9f), "the base stat: the sequence speed as is");
        Assert.That(AttackSpeedRate.Pc(130, 0.9f), Is.EqualTo((float)(1.3 * 0.9f)), "in double, then a float");
        Assert.That(AttackSpeedRate.Pc(130, 0.9f), Is.EqualTo(1.17f).Within(1e-6f));
        Assert.That(AttackSpeedRate.Pc(150, 2f), Is.EqualTo(3f), "the top of the clamp");
        Assert.That(AttackSpeedRate.Pc(200, 2f), Is.EqualTo(3f), "clamped to 1.5");
        Assert.That(AttackSpeedRate.Pc(10, 1f), Is.EqualTo(0.1f), "the bottom of the clamp");
        Assert.That(AttackSpeedRate.Pc(5, 1f), Is.EqualTo(0.1f), "clamped to 0.1");
        Assert.That(AttackSpeedRate.Pc(0, 1f), Is.EqualTo(0.1f), "no stat yet");
    }

    [Test]
    public void AMoveTypeThreeMotionKeepsItsSequenceSpeed()
    {
        Assert.That(AttackSpeedRate.Motion(150, 0.9f, 3), Is.EqualTo(0.9f), "SkillMotionData::FUN_140808000");
        Assert.That(AttackSpeedRate.Motion(150, 0.9f, 0), Is.EqualTo((float)(1.5 * 0.9f)));
        Assert.That(AttackSpeedRate.Motion(150, 0.9f, 2), Is.EqualTo((float)(1.5 * 0.9f)), "only move type 3 bypasses");
    }

    static SkillDataTable Table() => new(() => new[] { XDocument.Parse("<ms2>"
        + "<skill id=\"1\"><basic/><level value=\"1\"><motion sequenceName=\"A\" sequenceSpeed=\"0.9\"/></level></skill>"
        + "<skill id=\"2\"><basic/><level value=\"1\"><motion sequenceName=\"A\" sequenceSpeed=\"0.9\" movetype=\"3\"/></level></skill>"
        // 3: a hidden cooldown of 4 s at speed 2; 4: no cooldown, the sequence's combo window
        + "<skill id=\"3\"><basic mainType=\"1\"/><level value=\"1\" cooldown=\"4000\"><motion sequenceSpeed=\"2\"/></level></skill>"
        + "<skill id=\"4\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"B\" sequenceSpeed=\"2\"/></level></skill>"
        + "</ms2>") }, (e, n, _) => e.Elements(n).ToList());

    static CastRecord Record(SkillDataTable t, uint id, int sendTick = 0)
    {
        var d = t.GetSkillData(id);
        return new CastRecord { Skill = d, Level = d.GetLevelData(1), Motion = 0, Tick = sendTick, SendTick = sendTick };
    }

    [Test]
    public void TheCastsMotionSpeedIsTheOwnersAttackSpeedRate()
    {
        var t = Table();
        Assert.That(SkillCast.MotionSpeedScale(Record(t, 1), 130), Is.EqualTo(1.17f).Within(1e-6f));
        Assert.That(SkillCast.MotionSpeedScale(Record(t, 1), 50), Is.EqualTo(0.45f).Within(1e-6f));
        Assert.That(SkillCast.MotionSpeedScale(Record(t, 2), 130), Is.EqualTo(0.9f), "move type 3");
        Assert.That(SkillCast.MotionSpeedScale(new CastRecord(), 130), Is.EqualTo(1f), "no motion");
    }

    /// <summary>calc_pc_asiR of the global script: clip_value(x / 100, 0.1, 3) on map type 14, else to 1.5 as the Korean one.</summary>
    [Test]
    public void OnMapTypeFourteenAGlobalSkillGoesUpToThreeTimes()
    {
        var t = Table();
        CastRecord One(bool gms2, uint id = 1) { var r = Record(t, id, 1000); r.Skill.IsGms2Row = gms2; return r; }
        Assert.That(SkillCast.MotionSpeedScale(One(true), 250, 14), Is.EqualTo((float)(2.5 * 0.9f)));
        Assert.That(SkillCast.MotionSpeedScale(One(true), 400, 14), Is.EqualTo((float)(3.0 * 0.9f)));
        Assert.That(SkillCast.MotionSpeedScale(One(true), 250, 5), Is.EqualTo((float)(1.5 * 0.9f)), "another map type");
        Assert.That(SkillCast.MotionSpeedScale(One(true, 2), 250, 14), Is.EqualTo(0.9f), "move type 3");
        Assert.That(SkillCast.MotionSpeedScale(One(false), 250, 14), Is.EqualTo((float)(1.5 * 0.9f)), "a Korean row");

        int mapType = 14;
        var c = new SkillCooltimes(t.GetSkillData) { AttackSpeed = () => 250, MapType = () => mapType };
        c.StartCast(One(true, 3), null, 0f, 1000);
        Assert.That(c.Get(3).End, Is.EqualTo(1800u), "the hidden cooldown: 4 s / (2 * 2.5)");
    }

    /// <summary>The global fields of map type 14, where the cap is 3.</summary>
    [Test, GameData("gms2")]
    public void TheFieldsOfMapTypeFourteen()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var ids = Ms2.Formats.World.FieldData.Document(packs).Root!.Elements().Where(f => f.Descendants("property")
            .Any(p => (string)p.Attribute("mapType") == "14")).Select(f => (string)f.Attribute("id")).ToList();
        Assert.That(ids, Is.Not.Empty);
        TestContext.Out.WriteLine($"map type 14: {ids.Count} fields: {string.Join(", ", ids.Take(40))}");
    }

    [Test]
    public void TheHiddenCooldownAndTheComboWindowFollowTheAttackSpeed()
    {
        var t = Table();
        long speed = 50;
        var c = new SkillCooltimes(t.GetSkillData) { AttackSpeed = () => speed };
        c.StartCast(Record(t, 3, 1000), null, 0f, 1000);
        Assert.That(c.Get(3).End, Is.EqualTo(5000u), "4 s / (2 * 0.5)");
        speed = 150;
        var seq = new Ms2.Formats.Model.KfAnimation { Duration = 2.0 };
        seq.TextKeys.Add((1.2, "combo"));
        c.StartCast(Record(t, 4, 1000), seq, 0f, 1000);
        Assert.That(c.Get(4).End, Is.EqualTo(1400u), "the combo key 1.2 s / (2 * 1.5)");
    }

    /// <summary>The other players' casts read the motion's sequence speed and move type from the cast rows
    /// (<see cref="Ms2.Formats.World.SkillTable"/>): on the data, every skill's every level's motions there carry the same
    /// sequenceSpeed and movetype as the skill table the own cast reads. Prints how many motions play off 1 and how many keep their
    /// speed (move type 3).</summary>
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    [GameData]
    public void TheCastRowsCarryEveryMotionsSequenceSpeed(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = GameTables.Shared(packs, "en").Skills.Skills;
        var rows = Ms2.Formats.World.SkillTable.For(packs);
        int motions = 0, offOne = 0, raw = 0;
        var bad = new List<string>();
        foreach (var s in t.Rows)
            foreach (var lv in s.Levels)
            {
                if (!rows.Levels((int)s.Id).Any(r => r.Level == lv.Level)) continue;
                for (int m = 0; m < lv.Motions.Count; m++)
                {
                    var own = lv.Motions[m];
                    var row = rows.Motion((int)s.Id, lv.Level, m);
                    if (row == null) { bad.Add($"{s.Id} level {lv.Level} motion {m}: not in the cast rows"); continue; }
                    motions++;
                    if (own.SequenceSpeed != 1f) offOne++;
                    if (own.MoveType == AttackSpeedRate.RawSpeedMoveType) raw++;
                    if (row.SequenceSpeed != own.SequenceSpeed || row.MoveType != own.MoveType)
                        bad.Add($"{s.Id} level {lv.Level} motion {m}: rows {row.SequenceSpeed}/{row.MoveType}, skill table {own.SequenceSpeed}/{own.MoveType}");
                }
            }
        TestContext.Progress.WriteLine($"{env}: {motions} motions, {offOne} with a sequence speed off 1, {raw} of move type 3");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(motions, Is.GreaterThan(10000));
        Assert.That(offOne, Is.GreaterThan(0));

        // the sword basic attack at an attack speed of 130
        var sword = t.GetSkillData(200001).GetLevelData(1);
        var r = new CastRecord { Skill = sword.Skill, Level = sword, Motion = 0 };
        float seq = sword.Motions[0].SequenceSpeed;
        Assert.That(SkillCast.MotionSpeedScale(r, 130), Is.EqualTo(sword.Motions[0].MoveType == 3 ? seq : (float)(1.3 * seq)));
        TestContext.Progress.WriteLine($"{env}: 200001 motion 0 sequence speed {seq}, at attack speed 130 {SkillCast.MotionSpeedScale(r, 130)}");
    }
}
