using System;
using System.Collections.Generic;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The path tracer's glow lights of skill and attack effects (<see cref="EffectGlow"/>): the off path, the cap, the
/// pool and the light-part rule.</summary>
[TestFixture]
public class EffectGlowTests
{
    sealed class Fx : EffectGlow.IGlowing
    {
        public int GlowIndex { get; set; } = -1;
        public int GlowId { get; set; }
        public bool OwnLight { get; init; }
        public EffectGlow.Source S;
        public bool Glows = true;
        public int Sampled;
        public bool Sample(out EffectGlow.Source s)
        {
            Sampled++;
            s = S;
            return Glows;
        }
    }

    sealed class Sink : EffectGlow.ISink
    {
        public int Makes, Shows, Hides;
        public readonly bool[] Visible = new bool[EffectGlow.Cap];
        public readonly EffectGlow.Light[] Lights = new EffectGlow.Light[EffectGlow.Cap];
        public void Make(int slot) => Makes++;
        public void Show(int slot, in EffectGlow.Light light) { Shows++; Visible[slot] = true; Lights[slot] = light; }
        public void Hide(int slot) { Hides++; Visible[slot] = false; }
        public int VisibleCount { get { int n = 0; foreach (bool v in Visible) if (v) n++; return n; } }
    }

    const double M = 0.01;
    static readonly Vec3 Camera = new(0, 300, 800);

    static Fx Glow(double x, double z, float bright = 1f, double surface = 20000) =>
        new() { S = new EffectGlow.Source { At = new Vec3(x, 100, z), R = bright, G = bright * 0.6f, B = bright * 0.2f, Surface = surface, Size = 40 } };

    [Test]
    public void OffTakesNothingAndRunsNoStep()
    {
        var reg = new EffectGlow.Registry<Fx>();
        var sink = new Sink();
        var fx = new List<Fx>();
        for (int i = 0; i < 20; i++)
        {
            var f = Glow(i * 50, 0);
            fx.Add(f);
            Assert.That(reg.Enter(f), Is.False);
        }
        for (int frame = 0; frame < 10; frame++) reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(reg.Count, Is.Zero);
        Assert.That(reg.Frames, Is.Zero, "the per-frame step ran with glow lights off");
        Assert.That(reg.Samples, Is.Zero);
        Assert.That(sink.Makes + sink.Shows + sink.Hides, Is.Zero);
        foreach (var f in fx) Assert.That(f.Sampled, Is.Zero);
    }

    [Test]
    public void TurnedOffMidFieldTheLightsGoOutAndTheStepStops()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        for (int i = 0; i < 5; i++) reg.Enter(Glow(i * 100, 0));
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.EqualTo(5));
        reg.Clear(sink);
        Assert.That(sink.VisibleCount, Is.Zero);
        Assert.That(reg.Count, Is.Zero);
        long frames = reg.Frames;
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(reg.Frames, Is.EqualTo(frames));
    }

    [Test]
    public void TheCapHoldsUnderAHundredSpawns()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var rng = new Random(7);
        var live = new List<Fx>();
        for (int frame = 0; frame < 300; frame++)
        {
            // a hundred effects spawned over the first frames, then churn: some end, new ones start
            if (frame < 100) { var f = Glow(rng.Next(-2000, 2000), rng.Next(-2000, 2000), (float)rng.NextDouble()); reg.Enter(f); live.Add(f); }
            else if (rng.Next(3) == 0 && live.Count > 0)
            {
                int i = rng.Next(live.Count);
                reg.Leave(live[i]);
                live.RemoveAt(i);
                var f = Glow(rng.Next(-2000, 2000), rng.Next(-2000, 2000), (float)rng.NextDouble());
                reg.Enter(f); live.Add(f);
            }
            // a buffer with room for more still gets at most the cap
            reg.Frame(sink, Camera, EffectGlow.TracerLights, M);
            Assert.That(sink.VisibleCount, Is.LessThanOrEqualTo(EffectGlow.Cap));
            Assert.That(reg.Shown, Is.EqualTo(sink.VisibleCount));
        }
        Assert.That(reg.Count, Is.EqualTo(100));
        Assert.That(sink.VisibleCount, Is.EqualTo(EffectGlow.Cap));
        Assert.That(sink.Makes, Is.LessThanOrEqualTo(EffectGlow.Cap));
    }

    [Test]
    public void TheBudgetLeavesTheLampsTheirSlots()
    {
        // the sun, a full row buffer and a full lamp cap: no room
        Assert.That(EffectGlow.Budget(1 + 24 + 39), Is.Zero);
        Assert.That(EffectGlow.Budget(1 + 24 + 39 + 1), Is.Zero);
        Assert.That(EffectGlow.Budget(1 + 3 + 20), Is.EqualTo(EffectGlow.Cap));
        Assert.That(EffectGlow.Budget(1 + 24 + 35), Is.EqualTo(4));
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        for (int i = 0; i < 30; i++) reg.Enter(Glow(i * 60 - 900, 0));
        reg.Frame(sink, Camera, EffectGlow.Budget(1 + 24 + 36), M);
        Assert.That(sink.VisibleCount, Is.EqualTo(3));
        reg.Frame(sink, Camera, 0, M);
        Assert.That(sink.VisibleCount, Is.Zero);
    }

    [Test]
    public void ThePoolMakesNoNodeAfterWarmUp()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var rng = new Random(11);
        var live = new List<Fx>();
        for (int i = 0; i < 40; i++) { var f = Glow(rng.Next(-1500, 1500), rng.Next(-1500, 1500)); reg.Enter(f); live.Add(f); }
        for (int frame = 0; frame < 20; frame++) reg.Frame(sink, Camera, EffectGlow.Cap, M);
        int warm = sink.Makes;
        Assert.That(warm, Is.EqualTo(EffectGlow.Cap));
        for (int frame = 0; frame < 2000; frame++)
        {
            int i = rng.Next(live.Count);
            reg.Leave(live[i]);
            live[i] = Glow(rng.Next(-1500, 1500), rng.Next(-1500, 1500), (float)rng.NextDouble());
            reg.Enter(live[i]);
            foreach (var f in live) f.S.At = new Vec3(f.S.At.X + rng.Next(-5, 6), f.S.At.Y, f.S.At.Z);
            reg.Frame(sink, Camera, EffectGlow.Cap, M);
        }
        Assert.That(sink.Makes, Is.EqualTo(warm), "a light node was made after warm-up");
        Assert.That(sink.Shows, Is.GreaterThan(1000));
    }

    [Test]
    public void AnEffectWithItsOwnLightPartGetsNoGlowLight()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var own = new Fx { OwnLight = true, S = Glow(0, 0, 1f, 1e6).S };
        Assert.That(reg.Enter(own), Is.False);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(own.Sampled, Is.Zero);
        Assert.That(sink.VisibleCount, Is.Zero);
    }

    [Test]
    public void ALitEffectKeepsItsLightAgainstANearEqualOne()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var a = Glow(-200, 0, 1f);
        var b = Glow(200, 0, 0.95f);
        reg.Enter(a); reg.Enter(b);
        reg.Frame(sink, Camera, 1, M);
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(-200));
        // b now 20% brighter than a: under Hold, a keeps the light; no hide, no swap
        int hides = sink.Hides;
        for (int frame = 0; frame < 50; frame++)
        {
            b.S.R = frame % 2 == 0 ? 1.2f : 0.9f;
            reg.Frame(sink, Camera, 1, M);
            Assert.That(sink.Lights[0].At.X, Is.EqualTo(-200));
        }
        Assert.That(sink.Hides, Is.EqualTo(hides));
        // twice as bright: it takes the light
        b.S.R = 2f; b.S.G = 1.2f;
        reg.Frame(sink, Camera, 1, M);
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(200));
    }

    [Test]
    public void TheLightFollowsFadesAndGoesOutWithItsEffect()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var f = Glow(0, 0);
        reg.Enter(f);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        float full = sink.Lights[0].Energy;
        Assert.That(full, Is.GreaterThan(0));
        f.S.R *= 0.5f; f.S.G *= 0.5f; f.S.B *= 0.5f; f.S.At = new Vec3(50, 100, 0);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.Lights[0].Energy, Is.EqualTo(full * 0.5f).Within(1e-3 * full));
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(50));
        f.Glows = false;
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.Zero);
        f.Glows = true;
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.EqualTo(1));
        reg.Leave(f);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.Zero);
        Assert.That(reg.Count, Is.Zero);
    }

    [Test]
    public void TheLightIsALampsPhysicalLightAtTheEffectScale()
    {
        var s = new EffectGlow.Source { At = new Vec3(1, 2, 3), R = 0.8f, G = 0.4f, B = 0.2f, Surface = 40000, Size = 60 };
        Assert.That(EffectGlow.LightOf(s, M, out var l), Is.True);
        Span<float> c = stackalloc float[3];
        double e = NightLamps.Power(new[] { 0.8f, 0.4f, 0.2f }, 40000, M, 1f, EffectGlow.Scale, c);
        Assert.That(l.Energy, Is.EqualTo((float)e));
        Assert.That(l.R, Is.EqualTo(1f)); Assert.That(l.G, Is.EqualTo(0.5f)); Assert.That(l.B, Is.EqualTo(0.25f));
        Assert.That(l.Range, Is.LessThanOrEqualTo((float)EffectGlow.MaxRange));
        Assert.That(l.Range, Is.GreaterThanOrEqualTo(120f));
        Assert.That(EffectGlow.LightOf(new EffectGlow.Source { Surface = 100 }, M, out _), Is.False);
    }

    [Test]
    public void TheStepAllocatesNothingOnceWarm()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var fx = new List<Fx>();
        for (int i = 0; i < 60; i++) { var f = Glow(i * 40 - 1200, i % 7 * 100); reg.Enter(f); fx.Add(f); }
        for (int frame = 0; frame < 5; frame++) reg.Frame(sink, Camera, EffectGlow.Cap, M);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 200; frame++)
        {
            fx[frame % 60].S.R = frame % 3 * 0.4f;
            reg.Frame(sink, Camera, EffectGlow.Cap, M);
        }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}
