using System;
using System.Collections.Generic;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A glow light entering or leaving the pick set fades over <see cref="EffectGlow.FadeTime"/> instead of snapping:
/// no slot's energy moves by more than a quarter of its full light in one frame, and the fade is over in its time.</summary>
[TestFixture]
public class EffectGlowSnapProbe
{
    sealed class Fx : EffectGlow.IGlowing
    {
        public int GlowIndex { get; set; } = -1;
        public int GlowId { get; set; }
        public bool OwnLight { get; init; }
        public EffectGlow.Source S;
        public bool Sample(out EffectGlow.Source s) { s = S; return true; }
    }

    sealed class Sink : EffectGlow.ISink
    {
        public readonly bool[] Visible = new bool[EffectGlow.Cap];
        public readonly EffectGlow.Light[] Lights = new EffectGlow.Light[EffectGlow.Cap];
        public void Make(int slot) { }
        public void Show(int slot, in EffectGlow.Light light) { Visible[slot] = true; Lights[slot] = light; }
        public void Hide(int slot) => Visible[slot] = false;
        public double[] Energies()
        {
            var e = new double[EffectGlow.Cap];
            for (int i = 0; i < e.Length; i++) e[i] = Visible[i] ? Lights[i].Energy : 0;
            return e;
        }
        public int Count(Func<EffectGlow.Light, bool> which)
        {
            int n = 0;
            for (int i = 0; i < Visible.Length; i++) if (Visible[i] && which(Lights[i])) n++;
            return n;
        }
    }

    const double M = 0.01;
    const double Dt = 1.0 / 60;
    // the fade's frames at 60 fps, and one more
    static readonly int FadeFrames = (int)Math.Ceiling(EffectGlow.FadeTime / Dt) + 1;
    static readonly Vec3 Camera = new(0, 300, 800);

    static Fx Glow(double x, float bright) =>
        new() { S = new EffectGlow.Source { At = new Vec3(x, 100, 0), R = bright, G = bright, B = bright, Surface = 20000, Size = 40 } };

    static double FullOf(Fx f) => EffectGlow.LightOf(f.S, M, out var l) ? l.Energy : 0;

    // the largest one-frame energy change of any slot, as a share of full
    static double WorstStep(double[] a, double[] b, double full)
    {
        double worst = 0;
        for (int i = 0; i < a.Length; i++) worst = Math.Max(worst, Math.Abs(a[i] - b[i]) / full);
        return worst;
    }

    // runs frames at a budget, returning the worst one-frame step
    static double Run(EffectGlow.Registry<Fx> reg, Sink sink, int budget, int frames, double full)
    {
        double worst = 0;
        for (int f = 0; f < frames; f++)
        {
            var before = sink.Energies();
            reg.Frame(sink, Camera, budget, M, Dt);
            worst = Math.Max(worst, WorstStep(before, sink.Energies(), full));
        }
        return worst;
    }

    [Test]
    public void ABudgetDropFadesTheLightsOut()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var fx = new List<Fx>();
        for (int i = 0; i < 8; i++) { var f = Glow(i * 60, 1f); reg.Enter(f); fx.Add(f); }
        double full = FullOf(fx[0]);
        Assert.That(Run(reg, sink, 8, FadeFrames, full), Is.LessThanOrEqualTo(0.25), "the lights snapped on");
        Assert.That(sink.Count(l => Math.Abs(l.Energy - full) < 1e-3 * full), Is.EqualTo(8), "not at full after the fade time");
        // lamps cycled in: budget 8 -> 4
        Assert.That(Run(reg, sink, 4, 1, full), Is.LessThanOrEqualTo(0.25), "a glow light snapped off when the budget dropped");
        Assert.That(sink.Count(_ => true), Is.EqualTo(8), "the lights over the budget went out in one frame");
        Assert.That(Run(reg, sink, 4, FadeFrames, full), Is.LessThanOrEqualTo(0.25), "a glow light snapped off when the budget dropped");
        Assert.That(sink.Count(_ => true), Is.EqualTo(4), "the lights over the budget are still on after the fade time");
        Assert.That(sink.Count(l => Math.Abs(l.Energy - full) < 1e-3 * full), Is.EqualTo(4), "the kept lights dimmed");
    }

    [Test]
    public void ALightLosingItsPickFadesAndTheNewOneFadesIn()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var a = Glow(0, 1f);
        reg.Enter(a);
        double full = FullOf(a);
        Run(reg, sink, 1, FadeFrames, full);
        var b = Glow(10, 2f);   // twice as bright, beats Hold 1.5
        reg.Enter(b);
        double fullB = FullOf(b);
        // the budget of 1 holds the fading light too: a goes out, then b comes in
        Assert.That(Run(reg, sink, 1, FadeFrames, full), Is.LessThanOrEqualTo(0.25), "the pick swap snapped");
        Assert.That(sink.Count(l => l.At.X == 0), Is.Zero, "the old light is still on after the fade time");
        Assert.That(sink.Count(_ => true), Is.LessThanOrEqualTo(1), "over the budget");
        Assert.That(Run(reg, sink, 1, FadeFrames, fullB), Is.LessThanOrEqualTo(0.25), "the new light snapped on");
        Assert.That(sink.Count(l => l.At.X == 10 && Math.Abs(l.Energy - fullB) < 1e-3 * fullB), Is.EqualTo(1), "the new light is not at full");
    }

    [Test]
    public void WithRoomTheSwapCrossFades()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var a = Glow(0, 1f);
        var c = Glow(-400, 1f);
        reg.Enter(a); reg.Enter(c);
        double full = FullOf(a);
        Run(reg, sink, 2, FadeFrames, full);
        var b = Glow(10, 4f);   // the brightest: it takes the third slot
        reg.Enter(b);
        double fullB = FullOf(b);
        // budget 3: b takes the free slot at once and rises while nothing goes out
        Assert.That(Run(reg, sink, 3, FadeFrames, fullB), Is.LessThanOrEqualTo(0.25), "the new light snapped on");
        Assert.That(sink.Count(l => l.At.X == 10 && Math.Abs(l.Energy - fullB) < 1e-3 * fullB), Is.EqualTo(1), "the new light is not at full after the fade time");
        Assert.That(sink.Count(_ => true), Is.EqualTo(3));
    }

    [Test]
    public void ALightWhoseEffectLeavesFadesOut()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var a = Glow(0, 1f);
        reg.Enter(a);
        double full = FullOf(a);
        Run(reg, sink, 8, FadeFrames, full);
        reg.Leave(a);   // the effect removed while still bright
        Assert.That(Run(reg, sink, 8, 1, full), Is.LessThanOrEqualTo(0.25), "the light went out in one frame");
        Assert.That(sink.Count(_ => true), Is.EqualTo(1));
        Assert.That(Run(reg, sink, 8, FadeFrames, full), Is.LessThanOrEqualTo(0.25), "the light went out in one frame");
        Assert.That(sink.Count(_ => true), Is.Zero, "the light is still on after the fade time");
        Assert.That(reg.Count, Is.Zero);
    }

    [Test]
    public void LightsComingAndGoingNeverStep()
    {
        // churn: effects start and end, the budget moves with the lamps; every slot moves by at most one fade step a frame
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var rng = new Random(5);
        var live = new List<Fx>();
        double full = 0;
        int budget = 8;
        double worst = 0;
        for (int frame = 0; frame < 3000; frame++)
        {
            if (live.Count < 30 && rng.Next(4) == 0)
            {
                var f = Glow(rng.Next(-1500, 1500), (float)(0.2 + rng.NextDouble()));
                full = Math.Max(full, FullOf(f));
                reg.Enter(f); live.Add(f);
            }
            if (live.Count > 0 && rng.Next(5) == 0)
            {
                int i = rng.Next(live.Count);
                reg.Leave(live[i]); live.RemoveAt(i);
            }
            if (rng.Next(60) == 0) budget = rng.Next(0, EffectGlow.Cap + 1);
            var before = sink.Energies();
            reg.Frame(sink, Camera, budget, M, Dt);
            worst = Math.Max(worst, WorstStep(before, sink.Energies(), full));
        }
        Assert.That(worst, Is.LessThanOrEqualTo(Dt / EffectGlow.FadeTime + 1e-6), "a light stepped by more than one fade step");
    }
}
