using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The skills whose skill state leaves effect parts in the world when another skill cuts it (GitHub issue #197). A cast of a
/// level with a sequence name enters StateSkill (vfunc_59(0x10), mypc.cpp:1213-1216), so CStateManager::ChangeState
/// (statemanager.cpp:291-316) runs the old state's vfunc_5 first: it releases the motion effect, the loop effect and the tag
/// effects (stateskill.cpp:516-524, CEffectService::FUN_1411a69e0) unless the skill is notKeepEffect. A released effect with a
/// loop part stops whole; one without puts its attach type 1 nif parts under the world root at their world transform
/// (CNifEffect::vfunc_11, nifeffectparam.cpp:946-967). Only then the new state's vfunc_4 turns the body to the new record
/// (stateskill.cpp:442-450). Each such skill is one whose effect must keep its place and rotation when the next cast turns the
/// caster (Flame Wave, then a dash the other way). The end effect is inserted (an InsertEffect, kept by nothing): its attach
/// type 1 parts stay on the body and follow it.
/// </summary>
[DataFixture]
public class SkillCancelReleaseCensusTests
{
    const int FlameWave = 10300021;

    [Test, GameData]
    public void SkillsWhoseCancelLeavesPartsInTheWorld()
    {
        using var packs = new PackSet(DataSets.Dir());
        var skills = SkillTable.For(packs);
        var effects = new EffectTable(packs);
        var verdicts = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        Kind Of(string xml)
        {
            if (string.IsNullOrEmpty(xml)) return Kind.None;
            if (verdicts.TryGetValue(xml, out var k)) return k;
            var parts = effects.Get(xml);
            k = Kind.None;
            if (parts != null)
            {
                bool loop = false, attached = false;
                foreach (var p in parts)
                {
                    loop |= p.Loop;
                    attached |= p.AttachKind == 1 && p.Type == "nif";
                }
                k = !attached ? Kind.None : loop ? Kind.Looping : Kind.Released;
            }
            return verdicts[xml] = k;
        }
        var released = new SortedSet<int>();
        var looping = new SortedSet<int>();
        var notKept = new SortedSet<int>();
        var endFollows = new SortedSet<int>();
        int withSequence = 0;
        foreach (int id in skills.Ids)
        {
            bool sequence = false, rel = false, loop = false, end = false;
            foreach (var lv in skills.Levels(id))
                foreach (var m in lv.Motions)
                {
                    if (string.IsNullOrEmpty(m.SequenceName)) continue;
                    sequence = true;
                    foreach (var xml in KeptEffects(m))
                        switch (Of(xml))
                        {
                            case Kind.Released: rel = true; break;
                            case Kind.Looping: loop = true; break;
                        }
                    if (Of(m.EndEffect) == Kind.Released) end = true;
                }
            if (!sequence) continue;
            withSequence++;
            if (rel && skills.NotKeepEffect(id)) notKept.Add(id);
            else if (rel) released.Add(id);
            if (loop) looping.Add(id);
            if (end) endFollows.Add(id);
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {skills.Ids.Count} skills, {withSequence} with a sequence motion");
        TestContext.Out.WriteLine($"{DataSets.Var}:   released to the world by a cancel (attach type 1 parts keep their place and rotation): {released.Count} skills, {released.Count(i => i < 20000000)} below 20000000");
        TestContext.Out.WriteLine($"{DataSets.Var}:   the same but notKeepEffect (stopped at the cancel): {notKept.Count}");
        TestContext.Out.WriteLine($"{DataSets.Var}:   a looping kept effect with attach type 1 parts (stopped whole): {looping.Count}");
        TestContext.Out.WriteLine($"{DataSets.Var}:   an end effect with attach type 1 parts (inserted, stays on the body): {endFollows.Count}");
        TestContext.Out.WriteLine($"{DataSets.Var}:   released, first 40: {string.Join(" ", released.Take(40))}");
        Assert.That(released, Does.Contain(FlameWave), "Flame Wave's cast effect is released to the world by a cancel");
        Assert.That(withSequence, Is.GreaterThan(500));
    }

    /// <summary>The motion's effects the skill state keeps and its exit releases: the motion effect (m_n84), the loop effect
    /// (m_n88) and the tag effects (m_map138).</summary>
    static IEnumerable<string> KeptEffects(SkillMotion m)
    {
        if (!string.IsNullOrEmpty(m.MotionEffect)) yield return m.MotionEffect;
        if (!string.IsNullOrEmpty(m.LoopEffect)) yield return m.LoopEffect;
        if (m.TagEffects != null) foreach (var v in m.TagEffects.Values) yield return v;
    }

    enum Kind { None, Released, Looping }
}
