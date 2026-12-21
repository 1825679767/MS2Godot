using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CMagic::Init ends with FUN_141464b40 (magicdata.cpp:707, :2134-2155): the attack's arrow targetKeepEffect plays on the
/// record's target (m_nCasterId) unless the arrow is nonTarget 1, kept as m_nEffectId2 until the magic's dtor stops it (:409).
/// Client space: z up.
/// </summary>
[DataFixture]
public class MagicTargetKeepEffectTests
{
    const int T = 1000, Target = 9;
    static readonly Vector3 At = new(300, 0, 0);

    static readonly HitCandidate Me = new()
    {
        Id = 42, Position = Vector3.Zero, Body = SkillHit.PlayerBody(Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1,
    };

    static readonly HitCandidate Mob = new()
    {
        Id = Target, Position = At, Body = SkillHit.NpcBody(100, 80, 120, At, 0), Kind = HitKind.Npc, Hp = 100,
    };

    static readonly HitCandidate[] Objects = { Me, Mob };
    static readonly MagicOwner Owner = new(Vector3.Zero, 0, false, false, false, Pc: true);
    // a list per call: the fixture's plain and data builds run in parallel, a shared list was cleared under the other's read
    static List<MagicTargetKeepEffect> Keep(OwnTagMagics m)
    {
        var keep = new List<MagicTargetKeepEffect>();
        m.TargetKeepEffects(keep);
        return keep;
    }

    static SkillAttackData Attack(string arrow)
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
            + "<attack point=\"Hit_01\" targetCount=\"1\" attackMethodType=\"0\" magicPathID=\"600\">"
            + "<range rangeType=\"box\" distance=\"200\" height=\"100\" width=\"100\" applyTarget=\"1\"/>"
            + $"<arrow {arrow}/></attack></motion></level></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        return t.GetSkillData(100).GetLevelData(1).Motions[0].Attacks[0];
    }

    static readonly MagicPathTable Paths =
        new(XDocument.Parse("<ms2><type id=\"600\"><move lifeTime=\"0.2\" destroyTime=\"0.1\"/></type></ms2>"));

    static OwnTagMagics Made(SkillAttackData a, int target, Func<int, bool> hidden = null)
    {
        var m = new OwnTagMagics { OwnerHidden = hidden };
        Assert.That(m.Add(null, a, new CastRecord { CastId = 5 }, new List<SkillDamageTarget> { new(7, target, 0, Array.Empty<SkillDamageLink>()) },
            T, Paths, _ => Vector3.Zero, ownerId: 42, objects: Objects), Is.EqualTo(1));
        return m;
    }

    [Test]
    public void AnOwnerHiddenAtTheAddHasNoTargetKeepEffectEvenWhenShownLater()
    {
        // FUN_141464b40 runs once, from CMagic::Init, and tests COptimizer::FUN_14161ce60 (magicdata.cpp:2145)
        var attack = Attack("targetKeepEffect=\"Eff/keep.xml\"");
        bool hide = true;
        var m = Made(attack, Target, id => hide && id == 42);
        Assert.That(Keep(m), Is.Empty);
        hide = false;
        Assert.That(Keep(m), Is.Empty, "the test is not made again");
        var shown = Made(attack, Target, id => hide && id == 42);
        hide = true;
        Assert.That(Keep(shown), Has.Count.EqualTo(1), "hidden after the Add: the effect stays");
        hide = true;
        Assert.That(Keep(Made(attack, Target, id => id == 43)), Has.Count.EqualTo(1), "another owner is hidden");
    }

    [Test]
    public void TheTargetKeepEffectPlaysOnTheTargetUntilTheMagicGoes()
    {
        var m = Made(Attack("targetKeepEffect=\"Eff/keep.xml\""), Target);
        Assert.That(Keep(m).Select(e => (e.File, e.TargetId)), Is.EqualTo(new[] { ("Eff/keep.xml", Target) }), "from CMagic::Init");
        m.Tick(T + 250, 0, Owner, Objects, null, null, null, () => 0, null);
        Assert.That(m.Count, Is.EqualTo(1));
        Assert.That(Keep(m), Has.Count.EqualTo(1), "kept through the destroy state");
        for (int now = T + 260; now <= T + 600 && m.Count != 0; now += 10) m.Tick(now, 0, Owner, Objects, null, null, null, () => 0, null);
        Assert.That(m.Count, Is.EqualTo(0));
        Assert.That(Keep(m), Is.Empty, "the dtor stops it");
    }

    [Test]
    public void NoTargetOrNonTargetOneShowsNone()
    {
        Assert.That(Keep(Made(Attack("targetKeepEffect=\"Eff/keep.xml\""), 0)), Is.Empty, "m_nCasterId 0");
        Assert.That(Keep(Made(Attack("targetKeepEffect=\"Eff/keep.xml\" nonTarget=\"1\""), Target)), Is.Empty, "IsNonTargetOne");
        Assert.That(Keep(Made(Attack("targetKeepEffect=\"Eff/keep.xml\" nonTarget=\"2\""), Target)), Has.Count.EqualTo(1), "nonTarget 2");
    }

    /// <summary>
    /// Whole list: every skill attack of the data with a targetKeepEffect and a path row that makes a magic (magic control as
    /// CMagic::Init allows), made for a record on a target and ticked every 10 ms until it is gone (60 s at most): from the
    /// start to the last tick it lives, each magic shows the effect on the target (none for nonTarget 1), and none once it is
    /// gone. Counted: the skills and attacks, the nonTarget 1 ones, the magic control ones not made, those not ending in 60 s.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryTargetKeepEffectShowsWhileItsMagicLives(string env)
    {
        var packs = TestData.Packs(DataSets.DirOf(env));
        var tables = GameTables.Shared(packs, "en");
        var paths = tables.MagicPaths;
        int attacks = 0, nonTarget = 0, skipped = 0, noPath = 0, noEnd = 0;
        var skills = new HashSet<uint>();
        var bad = new List<string>();
        foreach (var skill in tables.Skills.Skills.Values)
        foreach (var level in skill.Levels)
        foreach (var motion in level.Motions)
        foreach (var a in motion.Attacks)
        {
            string file = a.Arrow.TargetKeepEffect;
            if (file.Length == 0) continue;
            if (paths.Get(a.MagicPathId, 0) == null) { noPath++; continue; }
            int control = skill.MagicControlEnable;
            if (!a.ArrowRecord && control == 2) { skipped++; continue; }
            var m = new OwnTagMagics();
            var tags = new List<SkillDamageTarget> { new(7, Target, 0, Array.Empty<SkillDamageLink>()) };
            int made = m.Add(skill, a, new CastRecord { CastId = 5 }, tags, T, paths, _ => Vector3.Zero, ownerId: 42, objects: Objects);
            if (made == 0) { bad.Add($"{skill.Id} {a.MagicPathId}: no magic"); continue; }
            attacks++;
            skills.Add(skill.Id);
            bool none = a.Arrow.IsNonTargetOne;
            if (none) nonTarget++;
            string Wrong(int now)
            {
                var k = Keep(m);
                int want = none ? 0 : m.Count;
                if (k.Count != want) return $"at +{now - T} ms {k.Count} effect(s), {m.Count} magic(s)";
                foreach (var e in k)
                    if (e.File != file || e.TargetId != Target) return $"at +{now - T} ms {e.File} on {e.TargetId}";
                return null;
            }
            string wrong = Wrong(T);
            int t = T;
            while (wrong == null && m.Count != 0 && t < T + 60_000)
            {
                t += 10;
                m.Tick(t, 0, Owner, Objects, null, null, null, () => 0, null);
                wrong = Wrong(t);
            }
            if (wrong != null) bad.Add($"{skill.Id} {a.MagicPathId}: {wrong}");
            else if (m.Count != 0) noEnd++;
        }
        TestContext.Out.WriteLine($"{env}: attacks with a targetKeepEffect made {attacks} ({skills.Count} skills), nonTarget 1 {nonTarget}, " +
            $"magic control not made {skipped}, no path row {noPath}, no end in 60 s {noEnd}, wrong {bad.Count}");
        Assert.That(attacks, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
