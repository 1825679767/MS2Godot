using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An attack's &lt;pause&gt; (SkillPause::Load @0x1407e10c0, skillattackdata.cpp:423-433) and StateSkill's hit pause that reads
/// it (Unk_SkillPauseEvent, stateskill.cpp:205-306): armed by an own hit's tag with the level's first attack that has a pause
/// at the hit's point, started by the "pauseEvent" key (or by the arm when the key came first), held for the duration less the
/// frame's lag, with the camera shake when the attack has a shake duration.
/// </summary>
[DataFixture]
public class SkillPauseEventTests
{
    static SkillLevelData Level(string attacks)
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\">" + attacks + "</level></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        return t.GetSkillData(100).GetLevelData(1);
    }

    const string Paused = "<motion sequenceName=\"A\"><attack point=\"Hit_01\"/><attack point=\"Hit_02\">"
        + "<pause pauseDuration=\"0.1\" pauseShakeDuration=\"0.2\" pauseAmp=\"5\"/></attack></motion>";

    [Test]
    public void TheAttacksFirstPauseChildIsRead()
    {
        var l = Level("<motion sequenceName=\"A\"><attack point=\"p\"><pause pauseDuration=\"0.08\" pauseShakeDuration=\"0.25\" pauseAmp=\"3\"/>"
            + "<pause pauseDuration=\"9\"/></attack><attack point=\"q\"/></motion>");
        var a = l.Motions[0].Attacks;
        Assert.That(a[0].Pause, Is.EqualTo(new SkillPause(0.08f, 0.25f, 3f)));
        Assert.That(a[0].Pause.Has, Is.True);
        Assert.That(a[0].Pause.ShakeRate, Is.EqualTo(4f).Within(1e-5));
        Assert.That(a[1].Pause.Has, Is.False);
        Assert.That(a[1].Pause.ShakeRate, Is.EqualTo(1f), "GetShakeRate's 1 without a shake");
    }

    [Test]
    public void TheAttackIsTheFirstWithAPauseAtThePointCaseSensitive()
    {
        var l = Level("<motion sequenceName=\"A\"><attack point=\"Hit_01\"/></motion>"
            + "<motion sequenceName=\"B\"><attack point=\"Hit_01\"><pause pauseDuration=\"0.1\"/></attack>"
            + "<attack point=\"Hit_01\"><pause pauseDuration=\"0.3\"/></attack></motion>");
        Assert.That(SkillPauseEvent.FindAttack(l, "Hit_01"), Is.SameAs(l.Motions[1].Attacks[0]));
        Assert.That(SkillPauseEvent.FindAttack(l, "hit_01"), Is.Null);
        Assert.That(SkillPauseEvent.FindAttack(l, "Hit_02"), Is.Null);
        Assert.That(SkillPauseEvent.FindAttack(null, "Hit_01"), Is.Null);
    }

    [Test]
    public void AHitArmsAndTheKeyStartsThePauseAndItsShake()
    {
        var l = Level(Paused);
        var p = new SkillPauseEvent();
        Assert.That(p.Arm(l, "Hit_01", 60, out _), Is.False, "Hit_01 has no pause");
        Assert.That(p.Attack, Is.Null);
        Assert.That(p.Arm(l, "Hit_02", 60, out _), Is.False, "armed, no key yet");
        Assert.That((p.Attack, p.IsRunning, p.Paused), Is.EqualTo((l.Motions[0].Attacks[1], false, false)));
        Assert.That(p.Start(10.0, 60, out double at), Is.True, "the attack's shake");
        Assert.That((at, p.IsRunning, p.Paused), Is.EqualTo((10.0, true, true)));
        var shake = SkillPauseEvent.Shake(p.Attack.Pause, at);
        Assert.That(shake.Start, Is.EqualTo(10.0));
        Assert.That(shake.End, Is.EqualTo(10.0 + 0.2f).Within(1e-6));
        Assert.That((shake.FadeStart, shake.Frequency, shake.Amplitude, shake.MinScale, shake.Vertical),
            Is.EqualTo((shake.End, 5f, 5f, 0f, false)));
        // a second hit while armed changes nothing
        Assert.That(p.Arm(l, "Hit_02", 60, out _), Is.False);
        Assert.That(p.IsRunning, Is.True);
    }

    [Test]
    public void AKeyBeforeTheHitWaitsAndTheArmStartsItAtTheKeysTime()
    {
        var l = Level(Paused);
        var p = new SkillPauseEvent();
        Assert.That(p.Start(4.0, 60, out _), Is.False);
        Assert.That(p.IsRunning, Is.False);
        Assert.That(p.Arm(l, "Hit_02", 60, out double at), Is.True);
        Assert.That((at, p.IsRunning, p.Paused), Is.EqualTo((4.0, true, true)));
        // the waiting key is used once: a stop and a new arm do not start again
        p.Stop();
        Assert.That(p.Arm(l, "Hit_02", 60, out _), Is.False);
        Assert.That(p.IsRunning, Is.False);
    }

    [Test]
    public void ThePauseEndsAfterItsDurationLessTheFramesLag()
    {
        var l = Level(Paused);
        var p = new SkillPauseEvent();
        p.Arm(l, "Hit_02", 60, out _);
        p.Start(1.0, 60, out _);
        // 60 fps: lag 1/60 - 0.016 = 0.000667; held while now - start <= 0.0993
        Assert.That(p.Update(1.099, 60), Is.False);
        Assert.That(p.Paused, Is.True);
        Assert.That(p.Update(1.1, 60), Is.True);
        Assert.That((p.Paused, p.IsRunning, p.Attack), Is.EqualTo((false, false, (SkillAttackData)null)));
        // 20 fps: lag 0.034, the pause lasts 0.066
        p.Arm(l, "Hit_02", 20, out _);
        p.Start(2.0, 20, out _);
        Assert.That(p.Update(2.065, 20), Is.False);
        Assert.That(p.Update(2.067, 20), Is.True);
    }

    [Test]
    public void AZeroDurationPausesOnlyAtThirtyFramesOrMoreButStillShakes()
    {
        var l = Level("<motion sequenceName=\"A\"><attack point=\"p\"><pause pauseShakeDuration=\"0.3\" pauseAmp=\"2\"/></attack></motion>");
        var p = new SkillPauseEvent();
        p.Arm(l, "p", 20, out _);
        Assert.That(p.Start(1.0, 20, out _), Is.True, "the shake");
        Assert.That((p.Paused, p.IsRunning), Is.EqualTo((false, false)));
        p.Stop();
        p.Arm(l, "p", 30, out _);
        Assert.That(p.Start(1.0, 30, out _), Is.True);
        Assert.That((p.Paused, p.IsRunning), Is.EqualTo((true, true)));
        Assert.That(p.Update(1.0011, 30), Is.True, "the 0.001 floor");
    }

    [Test]
    public void AStopClearsThePauseTheArmAndTheWaitingKey()
    {
        var l = Level(Paused);
        var p = new SkillPauseEvent();
        p.Arm(l, "Hit_02", 60, out _);
        p.Start(1.0, 60, out _);
        p.Stop();
        Assert.That((p.Paused, p.IsRunning, p.Attack), Is.EqualTo((false, false, (SkillAttackData)null)));
        p.Start(3.0, 60, out _);
        p.Stop();
        Assert.That(p.Arm(l, "Hit_02", 60, out _), Is.False, "no waiting key after the stop");
    }

    [Test]
    public void ThePauseKeyIsHeldByTheOwnKeyWalk()
    {
        var walk = new Ms2.Net.Replay.SkillTagEffects.Keys();
        walk.Set(new List<(double, string)> { (0.1, "Hit_01"), (0.12, "pauseEvent"), (0.2, "PauseEvent") }, null);
        Assert.That(walk.Count, Is.EqualTo(1));
        Assert.That(walk[0], Is.EqualTo((0.12, "pauseEvent", (string)null)));
    }

    [Test]
    public void ARunningPauseDoesNotAllocate()
    {
        var l = Level(Paused);
        var p = new SkillPauseEvent();
        for (int w = 0; w < 3; w++) { p.Arm(l, "Hit_02", 60, out _); p.Start(1.0, 60, out _); p.Update(1.05, 60); p.Update(2, 60); p.Stop(); }
        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                p.Arm(l, "Hit_02", 60, out _);
                p.Start(1.0 + i, 60, out _);
                p.Update(1.05 + i, 60);
                p.Update(2.0 + i, 60);
                p.Stop();
            }
        }), Is.Zero);
    }

    /// <summary>
    /// Every skill attack of the data with a pause reads it: each raw attack's first child carrying a pause attribute (the
    /// element names are listed: skilldata's &lt;pause&gt; and whatever the GMS2 per-skill files name it) against the level's
    /// read attack at the same motion and attack index, with the counts of attacks, skills and those with a shake; and the
    /// hit of each one that is not an arrow record arms a pause (<see cref="SkillPauseEvent.FindAttack"/> at its point).
    /// </summary>
    [Test, GameData]
    public void EveryAttackPauseIsRead()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var raw = new Dictionary<uint, XElement>();
        var elementNames = new SortedSet<string>();
        foreach (var n in GameTables.SkillFiles(packs))
        {
            var text = Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", n));
            // the element names as the files write them (the per-skill files' are mapped by the reader, SkillTable.ToSkillRows)
            foreach (System.Text.RegularExpressions.Match x in PauseElement.Matches(text)) elementNames.Add(x.Groups[1].Value);
            var doc = PerSkillFile.Id(n) == null ? GameStrings.Parse(packs.Read("Xml", n)) : XDocument.Parse(PerSkillFile.Wrap(n, text));
            foreach (var e in doc.Root?.Elements("skill") ?? Enumerable.Empty<XElement>())
                if (uint.TryParse((string)e.Attribute("id"), out var id)) raw[id] = e;
        }
        Assert.That(raw.Count, Is.GreaterThan(5000));
        int attacks = 0, withDuration = 0, withShake = 0, noPauseRows = 0, arrows = 0, armed = 0, sharedPoint = 0;
        var skills = new HashSet<uint>();
        var bad = new List<string>();
        foreach (var (id, e) in raw)
        {
            var d = tables.Skills.GetSkillData(id);
            foreach (var l in FeatureElements.Collect(packs, e, "level", "value"))
            {
                var lv = d?.GetLevelData(Xml.Int(l, "value"));
                var motions = l.Elements("motion").ToList();
                for (int m = 0; m < motions.Count; m++)
                {
                    var rawAttacks = motions[m].Elements("attack").ToList();
                    for (int i = 0; i < rawAttacks.Count; i++)
                    {
                        var p = rawAttacks[i].Elements().FirstOrDefault(x => x.Attribute("pauseDuration") != null
                            || x.Attribute("pauseShakeDuration") != null || x.Attribute("pauseAmp") != null);
                        var want = p == null ? default : new SkillPause(F(p, "pauseDuration"), F(p, "pauseShakeDuration"), F(p, "pauseAmp"));
                        if (!want.Has)
                        {
                            if (p != null) noPauseRows++;
                            continue;
                        }
                        if (lv == null || m >= lv.Motions.Count || i >= lv.Motions[m].Attacks.Count)
                        {
                            bad.Add($"{id} level {(string)l.Attribute("value")} motion {m} attack {i}: not read");
                            continue;
                        }
                        var read = lv.Motions[m].Attacks[i];
                        var got = read.Pause;
                        if (got != want) bad.Add($"{id} level {(string)l.Attribute("value")} motion {m} attack {i}: {got} != {want} ({p.Name})");
                        // the hit arms it (ArmPauseFromTag, stateskill.cpp:1311-1317) unless the record is an arrow one: the attack
                        // the cast fires at this motion and index (the tag's point), then a fresh pause armed from that point
                        var at = SkillAttackFire.AttackAt(new CastRecord { Level = lv, Motion = (byte)m }, i);
                        if (!ReferenceEquals(at, read))
                            bad.Add($"{id} level {(string)l.Attribute("value")} motion {m} attack {i}: the cast fires another attack");
                        else if (at.ArrowRecord) arrows++;
                        else
                        {
                            var pause = new SkillPauseEvent();
                            pause.Arm(lv, at.Point, 60f, out _);
                            if (pause.Attack?.Pause.Has != true)
                                bad.Add($"{id} level {(string)l.Attribute("value")} motion {m} attack {i}: its hit at {at.Point} arms nothing");
                            else if (!ReferenceEquals(pause.Attack, at)) sharedPoint++;     // an earlier attack at the same point arms (FindAttack's first)
                            armed++;
                        }
                        attacks++;
                        skills.Add(id);
                        if (want.Duration > 0) withDuration++;
                        if (want.ShakeDuration > 0) withShake++;
                    }
                }
            }
        }
        TestContext.Progress.WriteLine($"attack pause ({DataSets.Name}): {attacks} level attacks in {skills.Count} skills, {withDuration} with a duration, "
            + $"{withShake} with a shake, {noPauseRows} rows of zeros, {arrows} on an arrow record (never armed), {armed} armed by their hit ({sharedPoint} by an earlier attack at the same point); elements: {string.Join(", ", elementNames)}");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(30)));
        Assert.That(attacks, Is.GreaterThan(0));
        Assert.That(armed, Is.GreaterThan(0));
    }

    static readonly System.Text.RegularExpressions.Regex PauseElement = new(@"<(\w+)[^<>]*\bpause(?:Duration|ShakeDuration|Amp)\s*=");

    static float F(XElement e, string name) =>
        float.TryParse((string)e.Attribute(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0f;
}
