using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The extra rows of the global client's skill tooltip (FUN_1409dc700, @gms 0x1405418a0): the kind, the jobs and the
/// trophies a skill needs.</summary>
[DataFixture]
public class Gms2SkillTooltipTests
{
    static List<(string Text, string Color)> Rows(GameTables tables, SkillTooltipPlayer player, uint id, int level) =>
        SkillTooltip.Build(tables, player, id, level, 0, false)?["extraDescription"] is List<object> rows
            ? rows.Cast<Dictionary<string, object>>().Select(r => ((string)r["text"], (string)r["color"])).ToList() : null;

    /// <summary>Every skill: the kind row is the one of the file's kind, and each trophy of the first level is one line of a
    /// red row until the player has it.</summary>
    [Test, GameData]
    public void EverySkillNamesItsKindAndItsTrophies()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        bool gms2 = tables.Skills.Skills.IsGms2;
        var needy = new SkillTooltipPlayer { Jobs = new JobSystem(tables.Skills), Level = 60, MissingAchieveText = (id, grade) => $"trophy {id} {grade}" };
        var done = new SkillTooltipPlayer { Jobs = new JobSystem(tables.Skills), Level = 60 };
        string active = tables.Common("s_word_skill_active"), passive = tables.Common("s_word_skill_passive"), move = tables.Common("s_word_skill_move");
        Assert.That(gms2 ? new[] { active, passive, move } : [active, passive], Has.All.Not.Null.And.All.Not.Empty);       // only the GMS2 skills have the third kind
        int trophies = 0, moves = 0, free = 0, shown = 0;
        var bad = new List<string>();
        foreach (var s in tables.Skills.Skills.Values)
        {
            if (s.Tooltip != 0 || s.Levels.MinBy(l => l.Level) is not { } level) continue;
            if (Rows(tables, needy, s.Id, level.Level) is not { } rows) { bad.Add($"{s.Id}: no rows"); continue; }
            shown++;
            string kind = !gms2 ? s.IsPassive ? passive : active : s.Gms2Type switch { 0 => active, 1 => passive, 2 => move, _ => null };
            if (s.Gms2Type == 2) moves++;
            if (kind == null) free++;
            bool named = rows.Count > 0 && (rows[0].Text == active || rows[0].Text == passive || rows[0].Text == move);
            if (kind == null ? named : !named || rows[0].Text != kind) bad.Add($"{s.Id}: kind {(named ? rows[0].Text : "none")}");
            var need = s.ConditionAt(level.Level).Achieves;
            string line = string.Join("\n", need.Select(a => $"trophy {a.Id} {a.Grade}"));
            if (need.Count > 0) trophies++;
            if (rows.Any(r => r.Text.StartsWith("trophy ")) != need.Count > 0 || need.Count > 0 && !rows.Contains((line, "ff4040")))
                bad.Add($"{s.Id}: trophies");
            if (need.Count > 0 && Rows(tables, done, s.Id, level.Level).Count != rows.Count - 1) bad.Add($"{s.Id}: a trophy the player has");
        }
        Assert.That(bad, Is.Empty);
        Assert.That(shown, Is.GreaterThan(5000));
        Assert.That((trophies, moves, free > 0), Is.EqualTo(gms2 ? (15, 1, true) : (0, 0, false)));
    }

    /// <summary>FUN_1409e68a0: the job names in the file's order, allowed for a listed group and for everybody with group 1;
    /// a number that is no job group is left out.</summary>
    [Test, GameData("gms2")]
    public void TheJobsOfASkillAreNamed()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        string both = Ms2.Quest.ClientFormat.Format(tables.Common("s_word_enable_jobs"), $"{tables.JobGroupName(10)}, {tables.JobGroupName(30)}");
        Assert.That(tables.JobGroupName(30), Is.Not.Empty);
        Assert.That(SkillTooltip.Jobs(tables, 30, [10, 30]), Is.EqualTo((true, both)));
        Assert.That(SkillTooltip.Jobs(tables, 20, [10, 330, 30]), Is.EqualTo((false, both)));
        Assert.That(SkillTooltip.Jobs(tables, 20, [1, 30]).Allowed, Is.True);
        Assert.That(SkillTooltip.Jobs(tables, 20, [330]), Is.EqualTo((false, "")));
    }
}
