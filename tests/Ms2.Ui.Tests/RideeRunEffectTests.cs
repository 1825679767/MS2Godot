using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The two repeating sprint effects of a ridee (Ridee::UpdateRunEffects @0x141705b60, ridee.cpp:736-751, :781-796).</summary>
[DataFixture]
public class RideeRunEffectTests
{
    [Test]
    public void TheEffectIsMadeAgainOnlyWhenTheLastOneEnded()
    {
        var fx = new object();
        var run = new RideeRunEffect();
        var made = new List<double>();
        var stopped = new List<int>();
        double now = 10, ends = 0;
        bool keep() => run.Keep("Run.xml", fx, now, _ => now < ends, _ => { made.Add(now); ends = now + 5; return made.Count; }, stopped.Add);
        Assert.That(keep(), Is.True);
        for (int i = 1; i <= 60 * 12; i++) { now = 10 + i / 60.0; keep(); }
        Assert.That(made, Is.EqualTo(new[] { 10.0, 15, 20 }).Within(0.05), "a 5 s effect plays every 5 s and never over itself");
        Assert.That(run.Handle, Is.EqualTo(3));
        stopped.Clear();
        Assert.That(run.Stop(fx, stopped.Add), Is.True);
        Assert.That(stopped, Is.EqualTo(new[] { 3 }));
        Assert.That(run.Stop(fx, stopped.Add), Is.False);
    }

    [Test]
    public void AnEffectThatDrawsNothingIsNotMadeEachFrame()
    {
        var fx = new object();
        var run = new RideeRunEffect();
        int asked = 0;
        for (int i = 0; i < 120; i++) run.Keep("Run.xml", fx, i / 60.0, _ => false, _ => { asked++; return 0; }, _ => { });
        Assert.That(asked, Is.EqualTo(4), "each 0.6 s of 2 s");
        Assert.That(run.Handle, Is.Zero);
        Assert.That(run.Keep(null, fx, 9, _ => false, _ => 1, _ => { }), Is.False, "a row without one");
        Assert.That(run.Keep("Run.xml", null, 9, _ => false, _ => 1, _ => { }), Is.False, "no effect layer");
    }

    [Test]
    public void AnotherEffectLayerStartsAgainAtOnce()
    {
        var run = new RideeRunEffect();
        var stopped = new List<int>();
        Assert.That(run.Keep("Run.xml", new object(), 1, _ => true, _ => 4, stopped.Add), Is.True);
        var next = new object();
        Assert.That(run.Keep("Run.xml", next, 1.01, _ => true, _ => 5, stopped.Add), Is.True);
        Assert.That(stopped, Is.Empty, "the old layer's handle is not this one's");
        Assert.That(run.Handle, Is.EqualTo(5));
    }

    [Test]
    public void AFrameWithTheEffectLiveMakesNothing()
    {
        var fx = new object();
        var run = new RideeRunEffect();
        Func<int, bool> live = _ => true;
        Func<string, int> spawn = _ => 1;
        Action<int> stop = _ => { };
        run.Keep("Run.xml", fx, 0, live, spawn, stop);
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) run.Keep("Run.xml", fx, i, live, spawn, stop); }), Is.Zero);
    }

    /// <summary>The nine ridees of the raid's buffs (99910390-99910397, 99910401) name both, and each is an effect with parts.</summary>
    [Test, GameData]
    public void EveryRunEffectRowNamesAnEffect()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var effects = new EffectTable(packs);
        var rows = new List<int>();
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/") && e.Count(c => c == '/') == 1 && e.EndsWith(".xml")))
        {
            if (!int.TryParse(e[7..^4], out int id) || !RideData.HasAvailableRow(packs, id)) continue;
            var d = RideData.Load(packs, id);
            string[] named = { d.PressXEffectIdleNonstop, d.PressXEffectRunNonstop };
            if (named.All(string.IsNullOrEmpty)) continue;
            rows.Add(id);
            foreach (var path in named.Where(p => !string.IsNullOrEmpty(p))) Assert.That(effects.Get(path), Has.Count.GreaterThan(0), id + ": " + path);
        }
        Assert.That(rows, Is.SupersetOf(Enumerable.Range(99910390, 8).Append(99910401)));
    }
}
