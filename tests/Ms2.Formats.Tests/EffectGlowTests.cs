using System;
using System.Collections.Generic;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The path tracer's glow lights of skill and attack effects (<see cref="EffectGlow"/>): the off path, the cap, the
/// pool, the light-part rule, the fades, the surface cap, the particle sampling and the texture reads.</summary>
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
        Settle(reg, sink, EffectGlow.Budget(1 + 24 + 36));
        Assert.That(sink.VisibleCount, Is.EqualTo(3));
        // no room: the lights fade out, then their slots are free
        reg.Frame(sink, Camera, 0, M);
        Assert.That(sink.VisibleCount, Is.EqualTo(3));
        Settle(reg, sink, 0);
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
        Settle(reg, sink, 1);
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(-200));
        // b now 20% brighter than a: under Hold, a keeps the light at full; no dimming, no hide, no swap
        int hides = sink.Hides;
        float aFull = sink.Lights[0].Energy;
        for (int frame = 0; frame < 50; frame++)
        {
            b.S.R = frame % 2 == 0 ? 1.2f : 0.9f;
            reg.Frame(sink, Camera, 1, M);
            Assert.That(sink.Lights[0].At.X, Is.EqualTo(-200));
            Assert.That(sink.Lights[0].Energy, Is.EqualTo(aFull));
        }
        Assert.That(sink.Hides, Is.EqualTo(hides));
        // twice as bright: it takes the light once a's has faded out
        b.S.R = 2f; b.S.G = 1.2f;
        reg.Frame(sink, Camera, 1, M);
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(-200));
        Assert.That(sink.Lights[0].Energy, Is.LessThan(aFull).And.GreaterThan(0.8f * aFull));
        Settle(reg, sink, 1);
        Settle(reg, sink, 1);
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(200));
        Assert.That(EffectGlow.LightOf(b.S, M, out var bl), Is.True);
        Assert.That(sink.Lights[0].Energy, Is.EqualTo(bl.Energy));
    }

    [Test]
    public void TheLightFollowsFadesAndGoesOutWithItsEffect()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var f = Glow(0, 0);
        reg.Enter(f);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        float first = sink.Lights[0].Energy;
        Settle(reg, sink, EffectGlow.Cap);
        float full = sink.Lights[0].Energy;
        Assert.That(first, Is.GreaterThan(0).And.LessThan(0.25f * full), "a new light came on at once");
        f.S.R *= 0.5f; f.S.G *= 0.5f; f.S.B *= 0.5f; f.S.At = new Vec3(50, 100, 0);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.Lights[0].Energy, Is.EqualTo(full * 0.5f).Within(1e-3 * full));
        Assert.That(sink.Lights[0].At.X, Is.EqualTo(50));
        // dark: it holds its last light and fades out
        f.Glows = false;
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.EqualTo(1));
        Assert.That(sink.Lights[0].Energy, Is.LessThan(full * 0.5f).And.GreaterThan(full * 0.4f));
        Settle(reg, sink, EffectGlow.Cap);
        Assert.That(sink.VisibleCount, Is.Zero);
        f.Glows = true;
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.EqualTo(1));
        Settle(reg, sink, EffectGlow.Cap);
        reg.Leave(f);
        Assert.That(reg.Count, Is.Zero);
        reg.Frame(sink, Camera, EffectGlow.Cap, M);
        Assert.That(sink.VisibleCount, Is.EqualTo(1), "a leaving effect's light went out at once");
        Settle(reg, sink, EffectGlow.Cap);
        Assert.That(sink.VisibleCount, Is.Zero);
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

    // the frames of one fade at 60 fps, and one more
    static void Settle(EffectGlow.Registry<Fx> reg, Sink sink, int budget)
    {
        for (int i = 0; i <= Math.Ceiling(EffectGlow.FadeTime * 60); i++) reg.Frame(sink, Camera, budget, M);
    }

    [Test]
    public void ALongEmitterLightsAsMuchOfItsLengthAsItIsWide()
    {
        float m = EffectGlow.MaxSize;
        float Energy(double surface, double length, double width)
        {
            var s = new EffectGlow.Source { At = new Vec3(0, 0, 0), R = 0.8f, G = 0.6f, B = 1f, Surface = surface, Size = 150, Length = length, Width = width };
            Assert.That(EffectGlow.LightOf(s, M, out var l), Is.True);
            return l.Energy;
        }
        // up to MaxSize long all of it lights, and more surface lights more
        Assert.That(Energy(4e4, m, m / 4), Is.EqualTo(Energy(4e4, 0, 0)));
        Assert.That(Energy(2e4, m / 2, 0), Is.LessThan(Energy(4e4, m / 2, 0)));
        // a wide burst, as wide as long, keeps all of it however big
        Assert.That(Energy(4e6, 8 * m, 8 * m), Is.EqualTo(Energy(4e6, 0, 0)));
        // a beam four MaxSize long and thin lights as a quarter of it; four long and two wide as half
        Assert.That(Energy(4e4, 4 * m, 10), Is.EqualTo(Energy(1e4, 0, 0)).Within(1e-4).Percent);
        Assert.That(Energy(4e4, 4 * m, 2 * m), Is.EqualTo(Energy(2e4, 0, 0)).Within(1e-4).Percent);
        // so a thin beam's light no longer grows with its length: twice as long, twice the surface, the same light
        Assert.That(Energy(8e4, 8 * m, 10), Is.EqualTo(Energy(4e4, 4 * m, 10)).Within(1e-4).Percent);

        // the sums' axes: two equal parts 200 apart lie 100 along x and nothing across
        var sums = new EffectGlow.Sums();
        sums.Add(-100, 5, 0, 1, 1, 1, 10);
        sums.Add(100, 5, 0, 1, 1, 1, 10);
        Assert.That(sums.Result(out var at, out _, out _, out _, out _, out double length, out double width), Is.True);
        Assert.That(at.X, Is.Zero.Within(1e-9));
        Assert.That(length, Is.EqualTo(100).Within(1e-6));
        Assert.That(width, Is.Zero.Within(1e-6));
        // one long mesh is one part at its centre with its own moments: a 600-long strip, 60 wide, turned onto the diagonal
        double c = Math.Sqrt(0.5), l2 = 600.0 * 600 / 12, w2 = 60.0 * 60 / 12;
        var beam = new EffectGlow.Sums();
        beam.Add(0, 0, 0, 1, 1, 1, 36000, new EffectGlow.Moments { XX = c * c * (l2 + w2), YY = c * c * (l2 + w2), XY = c * c * (l2 - w2) });
        Assert.That(beam.Result(out _, out _, out _, out _, out _, out double bl, out double bw), Is.True);
        Assert.That(bl, Is.EqualTo(600 / Math.Sqrt(12)).Within(1e-6));
        Assert.That(bw, Is.EqualTo(60 / Math.Sqrt(12)).Within(1e-6));
        // a round blob of particles lies the same every way
        var blob = new EffectGlow.Sums();
        blob.Add(0, 0, 0, 1, 1, 1, 100, EffectGlow.Moments.Round(300));
        Assert.That(blob.Result(out _, out _, out _, out _, out _, out double rl, out double rw), Is.True);
        Assert.That(rl, Is.EqualTo(10).Within(1e-6));
        Assert.That(rw, Is.EqualTo(10).Within(1e-6));
        // three different axes come out largest first
        new EffectGlow.Moments { XX = 4, YY = 9, ZZ = 1 }.Axes(out double al, out double aw);
        Assert.That(al, Is.EqualTo(3).Within(1e-9));
        Assert.That(aw, Is.EqualTo(2).Within(1e-9));
        Assert.That(EffectGlow.LitSurface(new EffectGlow.Source { Surface = 400, Length = 100, Width = 5 }), Is.EqualTo(400));
        Assert.That(EffectGlow.LitSurface(new EffectGlow.Source { Surface = 400, Length = 4 * m, Width = 5 }), Is.EqualTo(100).Within(1e-9));
    }

    [Test]
    public void AParticleSystemIsSampledAtMostThirtyTwoTimesAndEveryParticleCounts()
    {
        for (int count = 1; count <= 500; count++)
        {
            int step = EffectGlow.ParticleStep(count), samples = 0, share = 0;
            for (int i = 0; i < count; i += step) { samples++; share += EffectGlow.ParticleShare(count, i, step); }
            Assert.That(samples, Is.LessThanOrEqualTo(EffectGlow.ParticleSamples), $"count {count}");
            Assert.That(share, Is.EqualTo(count), $"count {count}");
        }
        Assert.That(EffectGlow.ParticleStep(63), Is.EqualTo(2));
        // 95 equal particles of size 5: their quads' surface, 95 times 4 size squared
        const double size = 5;
        var sums = new EffectGlow.Sums();
        int st = EffectGlow.ParticleStep(95);
        for (int i = 0; i < 95; i += st) sums.Add(i, 0, 0, 0.5, 0.5, 0.5, 4 * size * size * EffectGlow.ParticleShare(95, i, st));
        Assert.That(sums.Result(out _, out _, out _, out _, out double surface, out _, out _), Is.True);
        Assert.That(surface, Is.EqualTo(95 * 4 * size * size).Within(1e-9));
    }

    [Test]
    public void NothingGlowingGivesNoLight()
    {
        var sums = new EffectGlow.Sums();
        Assert.That(sums.Result(out _, out _, out _, out _, out _, out _, out _), Is.False, "empty");
        // a part at alpha 0 gives off nothing (its radiance is times its alpha)
        sums.Add(1, 2, 3, 0, 0, 0, 500);
        sums.Add(double.NaN, 0, 0, 1, 1, 1, 500);
        sums.Add(1, 2, 3, 1, 1, 1, 0);
        Assert.That(sums.Result(out _, out _, out _, out _, out _, out _, out _), Is.False, "dark, non-finite or empty parts");
        sums.Add(10, 0, 0, 1, 0.5, 0, 100);
        sums.Add(30, 0, 0, 1, 0.5, 0, 300);
        Assert.That(sums.Result(out var at, out float r, out float g, out float b, out double area, out _, out _), Is.True);
        Assert.That(at.X, Is.EqualTo(25).Within(1e-9));
        Assert.That(r, Is.EqualTo(1f)); Assert.That(g, Is.EqualTo(0.5f)); Assert.That(b, Is.Zero);
        Assert.That(area, Is.EqualTo(400));
    }

    [Test]
    public void ATextureIsReadOnceAndAFailedReadIsReadAgain()
    {
        var cache = new EffectGlow.EmissionCache();
        // two askers while the read is in flight share it
        Assert.That(cache.Get("a", out var first), Is.True);
        Assert.That(cache.Get("a", out var again), Is.False);
        Assert.That(again, Is.SameAs(first));
        Assert.That(cache.Reads, Is.EqualTo(1));
        Assert.That(first.Value, Is.Null);
        // a throwing reader: unread and failed, the next asker reads it again
        first.Fill(() => throw new System.IO.IOException("pack busy"));
        Assert.That(first.Failed, Is.True);
        Assert.That(first.Value, Is.Null);
        Assert.That(cache.Get("a", out var retry), Is.True);
        Assert.That(cache.Reads, Is.EqualTo(2));
        retry.Fill(() => new[] { 0.5f, 0.25f, 0f });
        Assert.That(retry.Value, Is.EqualTo(new[] { 0.5f, 0.25f, 0f }));
        Assert.That(cache.Get("a", out var hit), Is.False);
        Assert.That(hit, Is.SameAs(retry));
        // no texture: dark, read once
        Assert.That(cache.Get("b", out var none), Is.True);
        none.Fill(() => null);
        Assert.That(none.Value, Is.EqualTo(new float[3]));
        Assert.That(cache.Get("b", out _), Is.False);
        Assert.That(cache.Reads, Is.EqualTo(3));
    }

    [Test]
    public void OnlyALightPartThePlayMakesIsItsOwnLight()
    {
        static List<EffectPart> Played(string xml) =>
            EffectRandom.PlayList(EffectTable.Parse(System.Xml.Linq.XDocument.Parse(xml)), 0, 7, new List<EffectPart>());
        // a random part whose light child is never picked (weight 0): the play makes no light, so it gets a glow light
        var unpicked = Played("""
            <ms2>
              <effect type="nif" filePath="glow.nif"/>
              <effect type="random" prob="1, 0"><effect type="nif" filePath="a.nif"/><effect type="light" loop="true"/></effect>
            </ms2>
            """);
        Assert.That(unpicked.Exists(p => p.Type == "light"), Is.False);
        Assert.That(EffectGlow.OwnLight(unpicked, default), Is.False);
        var picked = Played("""
            <ms2>
              <effect type="nif" filePath="glow.nif"/>
              <effect type="random" prob="0, 1"><effect type="nif" filePath="a.nif"/><effect type="light" loop="true"/></effect>
            </ms2>
            """);
        Assert.That(EffectGlow.OwnLight(picked, default), Is.True);
        var top = Played("""
            <ms2><effect type="nif" filePath="glow.nif"/><effect type="light" loop="true"/></ms2>
            """);
        Assert.That(EffectGlow.OwnLight(top, default), Is.True);
        // a light part the play skips for its owner (here one for the other gender) makes no light either
        var gendered = Played("""
            <ms2><effect type="nif" filePath="glow.nif"/><effect type="light" gender="0" loop="true"/></ms2>
            """);
        Assert.That(EffectGlow.OwnLight(gendered, new EffectOwner(0, 1, 0, false)), Is.False);
        Assert.That(EffectGlow.OwnLight(gendered, new EffectOwner(0, 0, 0, false)), Is.True);
    }

    [Test]
    public void TheStepAllocatesNothingOnceWarm()
    {
        var reg = new EffectGlow.Registry<Fx> { On = true };
        var sink = new Sink();
        var fx = new List<Fx>();
        for (int i = 0; i < 60; i++) { var f = Glow(i * 40 - 1200, i % 7 * 100); reg.Enter(f); fx.Add(f); }
        for (int frame = 0; frame < 5; frame++) reg.Frame(sink, Camera, EffectGlow.Cap, M);
        // the least of up to 5 windows (Alloc.Least): the thread's counter can jump once by a few KB on a loaded machine with
        // nothing allocated by the step; an allocation in the step is in every window
        long bytes = Alloc.Least(() =>
        {
            for (int frame = 0; frame < 200; frame++)
            {
                fx[frame % 60].S.R = frame % 3 * 0.4f;
                reg.Frame(sink, Camera, EffectGlow.Cap, M);
            }
        });
        Assert.That(bytes, Is.Zero);
    }
}
