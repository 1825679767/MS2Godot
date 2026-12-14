using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PC::vfunc_34's dot state change (pc.cpp:968-985): CDotDamageRecord::vfunc_1 (skillrecord.cpp:650-659) is the
/// hitImmuneBreak of the hit PC's own buff of the packet's key (<see cref="HitReaction.DotHitImmuneBreak"/>).
/// </summary>
[DataFixture]
public class DotHitImmuneBreakTests
{
    static readonly AdditionalLevelData Breaks = new() { Level = 1, HitImmuneBreak = 5 };
    static readonly AdditionalLevelData Plain = new() { Level = 1 };
    static AdditionalLevelData Level(uint id, ushort level) => id == 1 ? Breaks : id == 2 ? Plain : null;
    static BuffPacket Add(int key, uint id) => new(BuffPacket.Add, 5, key, 7, 0, new BuffState(0, 6000, id, 1, 1, 1), 0);

    [Test]
    public void TheHitPcsBuffOfTheKeyGivesTheValue()
    {
        var list = new AdditionalBuffList(Level);
        list.Apply(Add(10, 1));
        list.Apply(Add(11, 2));
        Assert.That((HitReaction.DotHitImmuneBreak(list.Find(10)), HitReaction.DotHitImmuneBreak(list.Find(11)),
            HitReaction.DotHitImmuneBreak(list.Find(12))), Is.EqualTo((5, 0, 0)), "breaking buff, plain buff, no buff");
        // the dot with the breaking buff enters StateHit; the plain one, a missing one, armor or a heal do not
        Assert.That(HitReaction.DotEntersHit(-20, 0, true, HitReaction.DotHitImmuneBreak(list.Find(10))), Is.True);
        Assert.That((HitReaction.DotEntersHit(-20, 0, true, HitReaction.DotHitImmuneBreak(list.Find(11))),
            HitReaction.DotEntersHit(-20, 0, true, HitReaction.DotHitImmuneBreak(list.Find(12))),
            HitReaction.DotEntersHit(-20, 3, true, HitReaction.DotHitImmuneBreak(list.Find(10))),
            HitReaction.DotEntersHit(20, 0, true, HitReaction.DotHitImmuneBreak(list.Find(10)))), Is.EqualTo((false, false, false, false)));
    }

    /// <summary>
    /// Every buff level of the data set with &lt;Offensive hitImmuneBreak&gt; above 0: each one's value reaches the dot test.
    /// KMS (restore) and GMS2 both give 1 or 5.
    /// </summary>
    [Test, GameData]
    public void EveryBreakingBuffLevelIsRead()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = GameTables.Shared(packs, "en").Additional;
        // the data's own layout names the set (a variable may point at either folder): only the KMS data has the
        // additional/ form (the restore data has both)
        bool gms2 = !packs.List("Xml").Any(n => n.StartsWith("additional/", StringComparison.OrdinalIgnoreCase));
        var values = new SortedDictionary<int, int>();
        int levels = 0;
        foreach (var a in table.LoadAll())
            foreach (var lv in a.Levels)
            {
                if (lv.HitImmuneBreak <= 0) continue;
                levels++;
                values[lv.HitImmuneBreak] = values.GetValueOrDefault(lv.HitImmuneBreak) + 1;
                Assert.That(HitReaction.DotEntersHit(-1, 0, true, lv.HitImmuneBreak), Is.True, $"effect {a.Id} level {lv.Level}");
            }
        TestContext.Progress.WriteLine($"hitImmuneBreak ({(gms2 ? "gms2" : "kms")} data): {levels} levels, values {string.Join(", ", values.Select(v => $"{v.Key}: {v.Value}"))}");
        Assert.That(levels, Is.EqualTo(gms2 ? 106 : 94));
        Assert.That(values.Keys, Is.EquivalentTo(new[] { 1, 5 }));
    }
}
