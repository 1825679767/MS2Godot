using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The copies of an effect nif in play (<see cref="EffectReferRings{T}"/>, CNifLoadingService::Load @0x141551ea0) and
/// the counts the parts ask for.</summary>
[DataFixture]
public class EffectReferRingsTests
{
    static string Play(EffectReferRings<string> rings, string file, bool own, int count, string copy)
    {
        var old = rings.Take(file, own, count);
        rings.Put(file, own, count, copy);
        return old;
    }

    [Test]
    public void ThePlayPastTheCountTakesTheOldest()
    {
        var r = new EffectReferRings<string>();
        var taken = Enumerable.Range(0, 7).Select(i => Play(r, "a.nif", true, 3, "p" + i)).ToArray();
        Assert.That(taken, Is.EqualTo(new[] { null, null, null, "p0", "p1", "p2", "p3" }));
        Assert.That(r.Held("a.nif", true), Is.EqualTo(3));
    }

    [Test]
    public void AForgottenCopyKeepsItsPlaceWithoutAName()
    {
        var r = new EffectReferRings<string>();
        foreach (var p in new[] { "p0", "p1", "p2" }) Play(r, "a.nif", true, 3, p);
        r.Forget("a.nif", true, "p1");
        r.Forget("a.nif", false, "p0");   // another ring
        r.Forget("b.nif", true, "p0");
        Assert.That(r.Held("a.nif", true), Is.EqualTo(3));
        var taken = Enumerable.Range(3, 4).Select(i => Play(r, "a.nif", true, 3, "p" + i)).ToArray();
        Assert.That(taken, Is.EqualTo(new[] { "p0", null, "p2", "p3" }));
    }

    [Test]
    public void FilesAndCasterGroupsAreApart()
    {
        var r = new EffectReferRings<string>();
        Play(r, "a.nif", true, 1, "own a");
        Assert.That(Play(r, "a.nif", false, 1, "other a"), Is.Null);
        Assert.That(Play(r, "b.nif", true, 1, "own b"), Is.Null);
        Assert.That(Play(r, "a.nif", true, 1, "own a2"), Is.EqualTo("own a"));
        Assert.That(Play(r, "a.nif", false, 1, "other a2"), Is.EqualTo("other a"));
    }

    [Test]
    public void AnotherCountStartsTheRingAnew()
    {
        var r = new EffectReferRings<string>();
        for (int i = 0; i < 3; i++) Play(r, "a.nif", true, 3, "p" + i);
        Assert.That(Play(r, "a.nif", true, 2, "q0"), Is.Null, "the three play on, uncounted");
        Assert.That(Play(r, "a.nif", true, 2, "q1"), Is.Null);
        Assert.That(Play(r, "a.nif", true, 2, "q2"), Is.EqualTo("q0"));
        r.Clear();
        Assert.That(Play(r, "a.nif", true, 2, "r0"), Is.Null);
    }

    [Test]
    public void APlayOnAFullRingAllocatesNothing()
    {
        var r = new EffectReferRings<string>();
        for (int i = 0; i < 8; i++) Play(r, "a.nif", false, 3, "p");
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Play(r, "a.nif", false, 3, "p");
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - b0, Is.LessThan(256));
    }

    /// <summary>Every counted part of the data: a nif part with a file, that does not loop, and no count of -1.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheCountsAreRead(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        int mine = 0, others = 0;
        var perNif = new Dictionary<string, HashSet<(int, int)>>();
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            foreach (var p in list.Where(p => p.MyReferCount != 0 || p.OtherReferCount != 0))
            {
                if (p.MyReferCount != 0) mine++;
                if (p.OtherReferCount != 0) others++;
                Assert.That(p.MyReferCount >= 0 && p.OtherReferCount >= 0 && p.TypeId == EffectSkipTable.TypeNif && !p.Loop && !string.IsNullOrEmpty(p.ReferKey), $"{entry} {p.FilePath}");
                if (!perNif.TryGetValue(p.ReferKey, out var set)) perNif[p.ReferKey] = set = new();
                set.Add((p.MyReferCount, p.OtherReferCount));
            }
            if (entry == "effect/ch/skill/wizard/eff_wizard_firetornado_hit_01.xml")
            {
                var p = list.Single();
                Assert.That((p.ReferCount(1), p.ReferCount(3), p.ReferCount(5), p.ReferCount(0)), Is.EqualTo((3, 2, 2, 2)));
                Assert.That(p.ReferKey, Is.EqualTo("ch/skill/wizard/eff_wizard_firetornado_hit_01_a.nif"));
            }
        }
        TestContext.Out.WriteLine($"{env}: {mine} parts with an own count, {others} with the others', {perNif.Count} nifs, {perNif.Count(k => k.Value.Count > 1)} with different counts");
        Assert.That(mine, Is.GreaterThan(200));
        Assert.That(others, Is.GreaterThan(200));
    }
}
