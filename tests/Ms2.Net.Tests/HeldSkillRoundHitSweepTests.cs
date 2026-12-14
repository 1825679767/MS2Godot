using System.Numerics;
using System.Text;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;
using static Ms2.Net.Tests.SkillSequenceSweepTests;

namespace Ms2.Net.Tests;

/// <summary>
/// Every held skill (&lt;kinds continue&gt;, m_bContinue) a job casts, over every level, motion and region attack: an npc in
/// the attack's area is hit by the attack's own magic fill (CMagic::FUN_141464d00, magicdata.cpp:1750-1862) in the first
/// round, and again in the next round after the round's mode 3 (CSkillRecord::SendSkill, skillrecord.cpp:441-450, which
/// empties the record's point groups, m_targets.RemoveAll). Before that, an attack with a pointGroupID hit once per cast and
/// every later round only paid its cost (GitHub issue #152, Chain Lightning).
/// Arrow records (attackMethodType 1) fill by their flight and keep no point group; attacks that hit no npc (no shape 1-4,
/// friendly only, no magic path row) are counted, not swept. MS2_HELDHIT_OUT names a file the rows are written to.
/// </summary>
[NonParallelizable]
[DataFixture]
public class HeldSkillRoundHitSweepTests
{
    [Test] [GameData("kms")] public void KmsHeldSkillsHitEveryRound() => Sweep("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2HeldSkillsHitEveryRound() => Sweep("MS2_GMS2_DATA");

    const int MobId = 7;
    static readonly MagicOwner Owner = new(Vector3.Zero, 0, true, false, false, Pc: true);

    static HitCandidate[] Objects(Vector3 mob) => new[]
    {
        new HitCandidate { Id = 42, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true,
            Kind = HitKind.Pc, Team = 1, Hp = 1 },
        new HitCandidate { Id = MobId, Position = mob, Body = SkillHit.PlayerBody(mob, 0), Kind = HitKind.Npc, Team = 0,
            Hp = 100, HpMax = 100 },
    };

    /// <summary>One round: the attack's magic made for the record and ticked until it fills (6 s at most).</summary>
    static SkillHitRequest Round(SkillData skill, SkillAttackData a, CastRecord r, HitCandidate[] objects, MagicPathTable paths,
        long serial)
    {
        var m = new OwnTagMagics();
        var tags = new[] { new SkillDamageTarget(serial, MobId, 0, Array.Empty<SkillDamageLink>()) };
        if (m.Add(skill, a, r, tags, 0, paths, null) == 0) return null;
        var sends = new List<SkillHitRequest>();
        var kept = KeptCastRecords.Of(r);
        for (int t = 0; t <= 6000 && sends.Count == 0; t += 16)
            m.Tick(t, 0, Owner, objects, kept, null, sends, () => 0, null);
        return sends.FirstOrDefault(s => s.Targets.Any(x => x.Id == MobId));
    }

    static void Sweep(string variable)
    {
        using var packs = new PackSet(DataDir(variable));
        var tables = Ms2.Ui.GameTables.Shared(packs, "en");
        var paths = tables.MagicPaths;
        var job = JobSkills(tables);
        var rows = new List<string>();
        var fails = new List<string>();
        var swept = new HashSet<uint>();
        int held = 0, attacks = 0, arrows = 0, noHit = 0, grouped = 0;
        foreach (uint id in job.OrderBy(i => i))
        {
            var skill = tables.Skills.Skills.GetSkillData(id);
            if (skill == null || !skill.Continue) continue;
            held++;
            foreach (var level in skill.Levels)
                for (int mo = 0; mo < level.Motions.Count; mo++)
                    for (int ai = 0; ai < level.Motions[mo].Attacks.Count; ai++)
                    {
                        var a = level.Motions[mo].Attacks[ai];
                        attacks++;
                        string key = $"{id} level {level.Level} motion {mo} attack {ai} group {a.PointGroupId}";
                        if (a.ArrowRecord) { arrows++; rows.Add(key + ": arrow record"); continue; }
                        if (a.Range.Shape is < 1 or > 4 || (a.Range.ApplyTarget & 1) == 0) { noHit++; rows.Add($"{key}: no npc hit (shape {a.Range.Shape}, applyTarget {a.Range.ApplyTarget})"); continue; }
                        SkillHitRequest first = null;
                        CastRecord r = null;
                        HitCandidate[] objects = null;
                        // the npc somewhere in the area: the posed centre, else along the facing (rotation z 0 faces -y)
                        SkillHit.AreaPose(a, Vector3.Zero, Vector3.Zero, out var centre, out _);
                        var spots = new List<Vector3> { centre };
                        for (int d = 25; d <= 1500; d += 25) spots.Add(new Vector3(0, -d, 0));
                        foreach (var spot in spots)
                        {
                            r = new CastRecord { Skill = skill, Level = level, CastId = 0x1122334455L, Motion = (byte)mo, AttackIndex = ai };
                            objects = Objects(spot);
                            first = Round(skill, a, r, objects, paths, 100);
                            if (first != null) break;
                        }
                        if (first == null)
                        {
                            noHit++;
                            rows.Add($"{key}: no npc hit (no fill in the area, magic path {a.MagicPathId})");
                            // an enemy attack with a point group must be swept, not passed over
                            if (a.PointGroupId != 0) fails.Add($"{key}: not reached by the sweep");
                            continue;
                        }
                        if (a.PointGroupId != 0) grouped++;
                        SkillCast.SendSkill(r, 1000);
                        var second = Round(skill, a, r, objects, paths, 101);
                        swept.Add(id);
                        string got = second == null ? "round 2 no hit" : $"round 2 hit, send count {second.SendCount}";
                        rows.Add($"{key}: {got}");
                        if (second == null || second.SendCount != 1) fails.Add($"{key}: {got}");
                    }
        }
        string summary = $"{variable}: held job skills {held}, attacks {attacks}, swept {attacks - arrows - noHit} "
            + $"(point groups {grouped}) over {swept.Count} skills, arrow records {arrows}, no npc hit {noHit}, fails {fails.Count}";
        var outFile = Environment.GetEnvironmentVariable("MS2_HELDHIT_OUT");
        if (!string.IsNullOrEmpty(outFile))
        {
            var sb = new StringBuilder(summary).AppendLine();
            foreach (var row in rows) sb.AppendLine(row);
            File.AppendAllText(outFile, sb.ToString());
        }
        TestContext.Progress.WriteLine(summary);
        Assert.That(swept, Does.Contain(10300031u), "Chain Lightning is a held job skill the sweep reaches");
        Assert.That(grouped, Is.GreaterThan(0), "held attacks with a point group are swept");
        Assert.That(fails, Is.Empty, string.Join("\n", fails.Take(30)));
    }
}
