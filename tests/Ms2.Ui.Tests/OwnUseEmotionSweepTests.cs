using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every emotion and action skill (main type 14 or 15) cast the way the emotion and action windows cast it:
/// MyPC::FUN_141525480 @0x141525480 (mypc.cpp:2379-2388) with remap 0 (uidynamicactiondialog.cpp:456,
/// uicoupleactiondialog.cpp:418, uimessenger.cpp:2015). The level is the book's (GetSkillLevel, mypc.cpp:2727), the record is
/// CreateSkillRecord's alone (skillslot.cpp:2143-2170, no FUN_141764e30 fallback), and FUN_141769b70's first test
/// (skillslot.cpp:3011-3012) refuses a level whose motions name a sequence. The sweep counts the rows on each data set and
/// checks the record against the client's rule row by row.
/// </summary>
[DataFixture]
public class OwnUseEmotionSweepTests
{
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static GameTables Tables(string env) => tablesBySet.Value ??= GameTables.Shared(PackSet.Shared(DataSets.DirOf(env)), "en");

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryEmotionCastsByTheWindowsRemapZeroRule(string env)
    {
        var tables = Tables(env);
        var w = new SlotWorld { Tables = tables.Skills, Jobs = new JobSystem(tables.Skills), Level = 99, Hp = 100, Sp = 1000, Ep = 100, Field = new SlotField() };
        int rows = 0, seq = 0, cast = 0, oldOther = 0;
        var why = new SortedDictionary<int, int>();
        var wrong = new List<string>();
        long id = 1;
        foreach (var s in tables.Skills.Skills.Values)
        {
            if (!s.IsEmotion) continue;
            rows++;
            var lv = s.Levels.FirstOrDefault();
            bool hasSeq = lv?.HasSequenceName ?? false;
            if (hasSeq) seq++;
            var old = SkillCast.Request(w, new CastWorld { GameTime = 100 }, new CastRequest(s.Id, 1, id++, 5000) { HasSequence = hasSeq }, _ => 0);
            if (old.Record?.Skill.Id != s.Id) oldOther++;
            var res = SkillCast.OwnUse(w, new CastWorld { GameTime = 100 }, new CastRequest(0, 0, id++, 5000), s.Id, false);
            if (res.Record is { } r)
            {
                cast++;
                if (hasSeq) wrong.Add($"skill {s.Id}: a sequence level cast with remap 0");
                if (r.Skill.Id != s.Id || r.HasSequence) wrong.Add($"skill {s.Id}: record {r.Skill.Id} seq {r.HasSequence}");
            }
            else
            {
                why[res.Why] = why.GetValueOrDefault(res.Why) + 1;
                if (hasSeq && res.Why != 1) wrong.Add($"skill {s.Id}: sequence level refused {res.Why}, not the remap test");
            }
        }
        TestContext.Out.WriteLine($"{env}: emotion/action skills {rows}, with a sequence {seq}, cast {cast}, refused [{string.Join(", ", why.Select(kv => $"{kv.Key}:{kv.Value}"))}], "
            + $"the quick slot chain's request gives another record or none for {oldOther}");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
        Assert.That(rows, Is.GreaterThan(0), "the data has emotion skills");
        Assert.That(cast, Is.GreaterThan(0), "emotions without a sequence cast");
    }
}
