using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using SkillMotion = Ms2.Formats.World.SkillMotion;
using Ms2.Net.Replay;
using NUnit.Framework;
using static Ms2.Net.Tests.SkillSequenceSweepTests;

namespace Ms2.Net.Tests;

/// <summary>
/// The own cast's motion start against the client's (GitHub issue #143: a dash spammed while running gave fewer dashes than
/// the client). StateSkill::FUN_1417f0940 (stateskill.cpp:2225-2251) plays the motion's sequence with bNoBlend when it is the
/// state's last sequence again (m_strSequence), the motion has a startNoneBlendDelay, it does not play idle on the skill's
/// end, or the skill is immediateActive; PlayAnimation's bForce then makes NiActorManager::SetTargetAnimation Reset (exe
/// 0x1409a20a0) and the sequence starts at once. Without it the body's KFM transition from the sequence it played runs, whose
/// BLEND holds the destination's first frame for its duration. So the motion's "end" key (the EndOfSequence that lets the
/// next cast in) comes at the hold plus end / speed after the play.
/// For every motion of every skill the jobs name (and the skills they change or combo into), on the male and the female
/// body, from the run and the idle sequence, after a cast of the same sequence and from the level's previous motion, the
/// port's start (<see cref="SkillMotion.StartsForced"/> and <see cref="SequenceStart"/>, as Player.PlaySkillSequence and
/// Player.PlaySequence take them) puts the end where the client does. A remote PC's or ridee's cast (RemotePc.PlaySkill,
/// the same StateSkill) cuts exactly where the client's bNoBlend does (<see cref="SequenceStart.RemoteCast"/>), and each body
/// keeps its own m_strSequence (<see cref="CastSequenceMemory"/>: a PC's, pc.cpp:682, and its ridee's, ridee.cpp:370), so a
/// cast on a mount leaves the rider's repeat cut as it was.
/// </summary>
[DataFixture]
public class SkillStartBlendSweepTests
{
    [Test] [GameData("kms")] public void KmsOwnSkillMotionsEndWhereTheClientsDo() => Sweep("MS2_DATA", true);
    [Test] [GameData("gms2")] public void Gms2OwnSkillMotionsEndWhereTheClientsDo() => Sweep("MS2_GMS2_DATA", false);

    const string Archive = "Resource/Model/Character";
    // the body's run and idle (kf files of the body folder, no KFM rows: a start from them takes the KFM's DEFAULT_NONSYNC)
    const string Run = "Run_A", Idle = "Idle_A";
    // a sequence the ridee's StateSkill plays (a mount's cast)
    const string MountCast = "Mount_Skill_A";

    /// <summary>The client's bNoBlend (stateskill.cpp:2241-2247), from the record's motion and skill rows.</summary>
    static bool ClientNoBlend(string sequence, string stateSequence, SkillMotion motion, int immediateActive)
    {
        bool noBlend = stateSequence == sequence;          // :2241 m_strSequence == strAnim
        if (motion.StartNoneBlendDelay != 0) noBlend = true;   // :2242-2243
        if (!motion.DoesPlayIdleOnSkillEnd) noBlend = true;    // :2244-2245
        if (immediateActive != 0) noBlend = true;          // :2246-2247
        return noBlend;
    }

    /// <summary>The port's StateSkill start through a body's own memory (<see cref="CastSequenceMemory"/>) whose last start
    /// was <paramref name="last"/> (null: none yet).</summary>
    static bool PortForced(SkillMotion motion, string last, bool immediateActive)
    {
        var memory = new CastSequenceMemory();
        if (last != null) memory.Start(null, last, false);
        return memory.Start(motion, motion.SequenceName, immediateActive);
    }

    /// <summary>The client's start hold: none for bNoBlend (Reset, then ActivateSequence at the next Update), else the KFM
    /// transition's BLEND hold (a row without its own transition takes DEFAULT_NONSYNC).</summary>
    static float ClientHold(bool noBlend, KfmFile kfm, string from, string to)
    {
        if (noBlend || from == to) return 0f;
        var tr = kfm.ByName(from) is { } a && kfm.ByName(to) is { } b ? kfm.GetTransition(a.Id, b.Id) : kfm.DefaultNonSync;
        return tr.Type == KfmFile.TransitionType.Blend ? tr.Duration : 0f;
    }

    /// <summary>The port's start hold: Player.PlaySkillSequence's forced flag, then Player.PlaySequence's transition
    /// (ActionAnims.Transition, else the KFM's default).</summary>
    static float PortHold(string from, string to, bool forced, KfmFile kfm)
    {
        if (SequenceStart.Cuts(from, to, forced)) return 0f;
        var tr = kfm.ByName(from) is { } a && kfm.ByName(to) is { } b ? kfm.GetTransition(a.Id, b.Id) : kfm.DefaultNonSync;
        return SequenceStart.Hold(tr);
    }

    static void Sweep(string variable, bool kms)
    {
        var spec = new NifSpec(NifXml());
        using var packs = new PackSet(DataDir(variable));
        var tables = Ms2.Ui.GameTables.Shared(packs, "en");
        var rows = SkillTable.For(packs);
        var ids = JobSkills(tables).OrderBy(x => x).ToList();
        var fails = new List<string>();
        var remoteFails = new List<string>();
        var mountFails = new List<string>();
        var seen = new HashSet<string>();
        int cases = 0, noBlend = 0, mountCases = 0;
        foreach (string bodyName in new[] { "male", "female" })
        {
            var kfm = KfmFile.LoadEntry(packs, Archive, $"{bodyName}/{bodyName}.kfm");
            var body = new BodyKfs(packs, spec, bodyName);
            foreach (uint id in ids)
            {
                if (tables.Skills.Skills.GetSkillData(id) is not { } skill) continue;
                foreach (var lv in skill.Levels)
                {
                    int count = rows.MotionCount((int)id, lv.Level);
                    string previous = null;
                    for (int m = 0; m < count; m++)
                    {
                        var mo = rows.Motion((int)id, lv.Level, m);
                        string seq = mo?.SequenceName;
                        if (string.IsNullOrEmpty(seq) || body.Get(seq) is not { } kf) { previous = null; continue; }
                        float end = Key(kf, "end");
                        if (end < 0) end = (float)kf.Duration;
                        float speed = AttackSpeedRate.Motion(100, mo.SequenceSpeed, mo.MoveType);
                        // (the sequence the body plays, the state's last sequence): from a run, after the same cast, from idle,
                        // and the level's next motion from the one before
                        var starts = new List<(string from, string last)> { (Run, null), (Run, seq), (Idle, null) };
                        if (previous != null && previous != seq) starts.Add((previous, previous));
                        foreach (var (from, last) in starts)
                        {
                            string key = $"{bodyName}|{seq}|{from}|{last == seq}|{mo.StartNoneBlendDelay}|{mo.DoesPlayIdleOnSkillEnd}|{skill.ImmediateActive != 0}|{speed}";
                            if (!seen.Add(key)) continue;
                            cases++;
                            bool nb = ClientNoBlend(seq, last, mo, skill.ImmediateActive);
                            if (nb) noBlend++;
                            float client = ClientHold(nb, kfm, from, seq) + end / speed;
                            bool forced = PortForced(mo, last, skill.ImmediateActive != 0);
                            float port = PortHold(from, seq, forced, kfm) + end / speed;
                            if (Math.Abs(client - port) > 1e-4f)
                                fails.Add($"{bodyName} skill {id} lv {lv.Level} motion {m} {seq} from {from}{(last == seq ? " (again)" : "")}: "
                                    + $"end {port:0.###} s after the play, client {client:0.###} s");
                            // a remote PC's cast of the same record: no crossfade exactly where the client cuts
                            double remote = SequenceStart.RemoteCast(from, seq, forced);
                            bool remoteCuts = nb || from == seq;
                            if (remote != (remoteCuts ? 0 : SequenceStart.RemoteCastBlend))
                                remoteFails.Add($"{bodyName} remote skill {id} lv {lv.Level} motion {m} {seq} from {from}{(last == seq ? " (again)" : "")}: "
                                    + $"crossfade {remote:0.###} s, client {(remoteCuts ? "cut" : "blend")}");
                        }
                        // the motion cast again on foot after a cast on the mount: the PC's own m_strSequence is still this one
                        // (the ridee's StateSkill took the mount's), so the repeat cuts as the client's does
                        if (bodyName == "male")
                        {
                            mountCases++;
                            var pc = new CastSequenceMemory();
                            var ridee = new CastSequenceMemory();
                            CastSequenceMemory.Owner(pc, null).Start(mo, seq, skill.ImmediateActive != 0);
                            CastSequenceMemory.Owner(pc, ridee).Start(null, MountCast, false);
                            if (pc.Last != seq || !CastSequenceMemory.Owner(pc, null).Start(mo, seq, skill.ImmediateActive != 0))
                                mountFails.Add($"skill {id} lv {lv.Level} motion {m} {seq}: after a mount cast the PC's last sequence is "
                                    + $"{pc.Last ?? "none"}, the repeat does not cut");
                        }
                        previous = seq;
                    }
                }
            }
        }
        TestContext.WriteLine($"{variable}: {ids.Count} skills, {cases} motion starts, {noBlend} of them bNoBlend, {fails.Count} off, "
            + $"remote {remoteFails.Count} off, {mountCases} repeats after a mount cast, {mountFails.Count} off");
        Assert.That(cases, Is.GreaterThan(1000), "the sweep found the job skills' motions");
        Assert.That(noBlend, Is.GreaterThan(0), "some starts are bNoBlend");
        if (kms)
        {
            // the issue's dash: Wizard Teleport (immediateActive) from a run ends at its 0.4 s end key, not a blend later
            var tp = rows.Motion(10300081, 1, 0);
            var kfm = KfmFile.LoadEntry(packs, Archive, "male/male.kfm");
            var kf = new BodyKfs(packs, spec, "male").Get(tp.SequenceName);
            float port = PortHold(Run, tp.SequenceName, tp.StartsForced(null, tables.Skills.Skills.GetSkillData(10300081).ImmediateActive != 0), kfm)
                + Key(kf, "end") / AttackSpeedRate.Motion(100, tp.SequenceSpeed, tp.MoveType);
            Assert.That(port, Is.EqualTo(0.4f).Within(1e-4f), "Wizard_Teleport_A from a run");
        }
        Assert.That(fails, Is.Empty, $"{fails.Count} of {cases} starts off, first: {string.Join("\n", fails.Take(20))}");
        Assert.That(remoteFails, Is.Empty, $"{remoteFails.Count} of {cases} remote starts off, first: {string.Join("\n", remoteFails.Take(20))}");
        Assert.That(mountFails, Is.Empty, $"{mountFails.Count} of {mountCases} repeats after a mount cast off, first: {string.Join("\n", mountFails.Take(20))}");
    }
}
