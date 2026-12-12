using System;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The day and night cycle's night lamp lights (<see cref="NightLamps"/>): the pick, the cap and which draws take them
/// (<see cref="FieldLightSet.Unlit"/>).</summary>
[DataFixture]
public class NightLampsTests
{
    static FieldEntity Point(string position, string range)
    {
        var raw = new XEntity { Id = "light", ModelName = "MS2PointLight" };
        raw.Props["Position"] = position;
        raw.Props["Range"] = range;
        var flat = new FlatModel { Name = "MS2PointLight" };
        flat.Mixins.Add("PointLight"); flat.Mixins.Add("Light");
        flat.Props["ConstantAttenuation"] = "1"; flat.Props["LinearAttenuation"] = "0"; flat.Props["LightPriority"] = "50";
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    static FieldEntity Mesh(bool lightable)
    {
        var flat = new FlatModel { Name = "mesh" };
        flat.Mixins.Add("Mesh");
        if (lightable) flat.Mixins.Add("Lightable");
        flat.Props["MaxPointLights"] = "3";
        flat.Props["MaxSpotLights"] = "2";
        return new FieldEntity { Raw = new XEntity { Id = "r", ModelName = "mesh" }, Flat = flat };
    }

    static NightLamps.Lamp Lamp(double x, double y = 0, float range = 400) => new(new Vec3(x, y, 300), range);

    [Test]
    public void RangeFollowsTheHeadHeightWithinBounds()
    {
        Assert.That(NightLamps.RangeFor(250), Is.EqualTo(500f));
        Assert.That(NightLamps.RangeFor(10), Is.EqualTo(NightLamps.MinRange));
        Assert.That(NightLamps.RangeFor(5000), Is.EqualTo(NightLamps.MaxRange));
    }

    [Test]
    public void LightsAreWarmDarkByDefaultFactorAndFallOffAtTheirRange()
    {
        var set = new FieldLightSet();
        Assert.That(NightLamps.Add(set, new[] { Lamp(0, range: 500) }), Is.EqualTo(1));
        var l = set.Lights.Single();
        Assert.That(l.Night, Is.True);
        Assert.That(l.Entity, Is.Null);
        Assert.That(l.Diffuse[0], Is.GreaterThan(l.Diffuse[1]).And.GreaterThan(l.Diffuse[2]), "warm");
        Assert.That(l.Ambient, Is.All.Zero);
        Assert.That(l.Specular, Is.All.Zero);
        Assert.That(1f / (l.Constant + l.Linear * 500 + l.Quadratic * 500 * 500), Is.EqualTo(1f / (1f + NightLamps.Falloff)).Within(1e-6));
        Assert.That(set.NightLights, Is.EqualTo(1));
        Assert.That(set.AutomaticRelighting, Is.False, "a night lamp is no light of the field's");
    }

    [Test]
    public void CapKeepsTheEffectSlotsAndBoundsTheCount()
    {
        var many = Enumerable.Range(0, 40).Select(i => Lamp(i * 1000.0)).ToArray();
        var set = new FieldLightSet();
        Assert.That(NightLamps.Add(set, many), Is.EqualTo(NightLamps.Cap));
        Assert.That(set.Lights.Count, Is.EqualTo(NightLamps.Cap));
        Assert.That(FieldLightSet.MaskBits - set.Lights.Count, Is.GreaterThanOrEqualTo(NightLamps.EffectReserve));
        Assert.Throws<System.InvalidOperationException>(() => NightLamps.Add(set, many));

        // a field with its own lights: fewer, never into the effect slots
        var own = FieldLightSet.Read(Enumerable.Range(0, 5).Select(i => Point($"{-100000 - i * 1000}, 0, 0", "100")).ToArray());
        Assert.That(NightLamps.Add(own, many), Is.EqualTo(FieldLightSet.MaskBits - NightLamps.EffectReserve - 5));
        Assert.That(own.Lights.Take(5).All(l => !l.Night) && own.Lights.Skip(5).All(l => l.Night), Is.True, "after the field's own");
        var full = FieldLightSet.Read(Enumerable.Range(0, 14).Select(i => Point($"{-100000 - i * 1000}, 0, 0", "100")).ToArray());
        Assert.That(NightLamps.Add(full, many), Is.Zero);
    }

    [Test]
    public void LampWithItsOwnLightGetsNone()
    {
        var set = FieldLightSet.Read(new[] { Point("0, 0, 300", "250") });
        Assert.That(NightLamps.Add(set, new[] { Lamp(100), Lamp(1000) }), Is.EqualTo(1));
        Assert.That(set.Lights[1].Position.X, Is.EqualTo(1000));
    }

    [Test]
    public void FieldLightWithinTheGlowsReachAlsoCounts()
    {
        // the field light (reach 100) does not reach the glow's head 300 away, but lies within the glow's own reach (400)
        var set = FieldLightSet.Read(new[] { Point("0, 0, 300", "100") });
        Assert.That(NightLamps.HasOwnLight(set, new Vec3(300, 0, 300)), Is.False);
        Assert.That(NightLamps.HasOwnLight(set, new Vec3(300, 0, 300), 400), Is.True);
        Assert.That(NightLamps.Add(set, new[] { Lamp(300), Lamp(2000) }), Is.EqualTo(1));
    }

    [Test]
    public void TracedLightsEveryLampWithoutItsOwnLightPastTheCap()
    {
        // the path tracer's form: the same rule as the raster's (a lamp a field light reaches gets none), past the raster's
        // cap up to its own
        var set = FieldLightSet.Read(new[] { Point("0, 0, 300", "250") });
        var many = Enumerable.Range(0, 40).Select(i => Lamp(1000 * i)).ToArray();
        var traced = NightLamps.Traced(set, many, 64);
        Assert.That(traced, Has.Count.EqualTo(39));
        Assert.That(traced.Select(l => l.Head.X), Has.No.Member(0.0));
        Assert.That(set.Lights, Has.Count.EqualTo(1), "the field's set is left as it was");
        int cap = NightLamps.CapFor(set);
        Assert.That(cap, Is.LessThan(39));
        Assert.That(NightLamps.Add(set, many), Is.EqualTo(cap), "the raster's set keeps its cap");
        Assert.That(NightLamps.Traced(set, many, 64), Has.Count.EqualTo(39), "the raster's night lamps are no field light of their own");
    }

    [Test]
    public void TracedKeepsItsCapAndPicksSpreadOutAsTheRaster()
    {
        // more lamps than the tracer's light buffer holds: never more than the cap; lamps of one power (here none known)
        // picked as the raster picks (the first, then the farthest from those picked)
        var many = Enumerable.Range(0, 100).Select(i => Lamp(100 * i, (i % 7) * 50)).ToArray();
        Assert.That(NightLamps.Traced(new FieldLightSet(), many, 39), Has.Count.EqualTo(39));
        var lamps = new[] { Lamp(0), Lamp(100), Lamp(200), Lamp(300), Lamp(5000), Lamp(2500) };
        var set = new FieldLightSet();
        NightLamps.Add(set, lamps);
        var traced = NightLamps.Traced(new FieldLightSet(), lamps, 3);
        Assert.That(traced.Select(l => l.Head.X), Is.EqualTo(new[] { 0.0, 5000.0, 2500.0 }));
        Assert.That(traced.Select(l => l.Head.X), Is.EqualTo(set.Lights.Select(l => l.Position.X).Take(3)));
        Assert.That(NightLamps.Traced(new FieldLightSet(), lamps, 0), Is.Empty);
    }

    /// <summary>The tracer's pick weighs distance by reach: one bright lamp among dim ones at one spot is kept over the first
    /// of them, and the far dim lamp still comes next; the raster's pick keeps the first dim one.</summary>
    [Test]
    public void TracedPicksTheBrightLampAmongDimOnes()
    {
        static NightLamps.Lamp At(double x, float emit) =>
            new(new Vec3(x, 0, 300), 400, Size: 20, Emit: new[] { emit, emit, emit }, Surface: 400);
        var lamps = new[] { At(0, 0.05f), At(0, 0.05f), At(0, 0.05f), At(0, 0.05f), At(0, 0.05f), At(0, 1f), At(3000, 0.05f) };
        var traced = NightLamps.Traced(new FieldLightSet(), lamps, 2);
        Assert.That(traced, Has.Count.EqualTo(2));
        Assert.That(traced[0].Emit[0], Is.EqualTo(1f), "the bright lamp first");
        Assert.That(traced[1].Head.X, Is.EqualTo(3000.0), "then the far dim one");
        var raster = NightLamps.Spread(lamps.ToList(), 2);
        Assert.That(raster[0].Emit[0], Is.EqualTo(0.05f), "the raster's pick keeps the first");
        // a lamp whose emission is not known takes the median reach
        var mixed = new[] { At(0, 0.05f), new NightLamps.Lamp(new Vec3(4000, 0, 300), 400), At(0, 1f) };
        Assert.That(NightLamps.Traced(new FieldLightSet(), mixed, 2).Select(l => l.Head.X), Is.EqualTo(new[] { 0.0, 4000.0 }));
    }

    [Test]
    public void OnlyAGlowingObjectLightsByDay()
    {
        Assert.That(Lamp(0).DayLit, Is.False);
        Assert.That(new NightLamps.Lamp(new Vec3(0, 0, 0), 300, new[] { 1f, 0.5f, 0.2f }).DayLit, Is.True);
    }

    [Test]
    public void GlowRangeFollowsTheSizeWithinBounds()
    {
        Assert.That(NightLamps.RangeForSize(10), Is.EqualTo(NightLamps.MinGlowRange));
        Assert.That(NightLamps.RangeForSize(120), Is.EqualTo(120 * NightLamps.GlowReach));
        Assert.That(NightLamps.RangeForSize(5000), Is.EqualTo(NightLamps.MaxRange));
    }

    [Test]
    public void GlowColourKeepsItsOwnHueAndWarmsGrey()
    {
        // a saturated blue gem: blue, at the glow strength
        var blue = NightLamps.GlowColour(new(0.1f, 0.2f, 0.8f, 0.5f));
        Assert.That(blue[2], Is.EqualTo(NightLamps.GlowStrength).Within(1e-5));
        Assert.That(blue[0], Is.LessThan(blue[2] / 4));
        // a grey window glow: the lamps' warm colour scaled to the glow strength
        var grey = NightLamps.GlowColour(new(0.17f, 0.17f, 0.17f, 0.26f));
        for (int k = 0; k < 3; k++)
            Assert.That(grey[k], Is.EqualTo(NightLamps.Colour[k] / NightLamps.Colour[0] * NightLamps.GlowStrength).Within(1e-5));
        // too few lit texels: none (a door frame's trim)
        Assert.That(NightLamps.GlowColour(new(0.5f, 0.5f, 0.5f, 0.001f)), Is.Null);
        Assert.That(NightLamps.GlowColour(new(0, 0, 0, 0)), Is.Null);
    }

    [Test]
    public void GlowLightTakesItsOwnColour()
    {
        var set = FieldLightSet.Read(System.Array.Empty<FieldEntity>());
        var c = new[] { 0.2f, 0.4f, 1.6f };
        NightLamps.Add(set, new[] { new NightLamps.Lamp(new Vec3(0, 0, 300), 300, c), Lamp(5000) });
        Assert.That(set.Lights[0].Diffuse, Is.EqualTo(c));
        Assert.That(set.Lights[0].Diffuse, Is.Not.SameAs(c));
        Assert.That(set.Lights[1].Diffuse, Is.EqualTo(NightLamps.Colour));
    }

    [Test]
    public void PicksSpreadOutFarthestFirst()
    {
        // a cluster at 0..300 and lamps at 5000 and 2500: the first, then the farthest, then the one between
        var lamps = new[] { Lamp(0), Lamp(100), Lamp(200), Lamp(300), Lamp(5000), Lamp(2500) };
        var set = new FieldLightSet();
        NightLamps.Add(set, lamps);
        Assert.That(set.Lights.Select(l => l.Position.X).Take(3), Is.EqualTo(new[] { 0.0, 5000.0, 2500.0 }));
        Assert.That(set.Lights.Count, Is.EqualTo(6));
    }

    [Test]
    public void ReceiverTakesTheTwoNearestThatReach()
    {
        var set = new FieldLightSet();
        NightLamps.Add(set, new[] { Lamp(0), Lamp(300), Lamp(600), Lamp(5000) });
        // the pick order: 0, 5000, then 600 (farther from both), then 300
        var x = set.Lights.Select(l => l.Position.X).ToArray();
        Assert.That(x, Is.EqualTo(new[] { 0.0, 5000.0, 600.0, 300.0 }));
        uint lit(Vec3 c, float r, bool lightable) => ~set.Unlit(Mesh(lightable), c, r) & 0b1111u;
        // at 250: all of 0, 300 and 600 reach; a receiver takes the two nearest (300 and 0)
        Assert.That(lit(new Vec3(250, 0, 0), 100, true), Is.EqualTo((1u << 3) | (1u << 0)));
        // an entity outside the relight takes every one that reaches it
        Assert.That(lit(new Vec3(250, 0, 0), 100, false), Is.EqualTo((1u << 3) | (1u << 0) | (1u << 2)));
        // far from all: none, and the effect slots stay as they were
        Assert.That(set.Unlit(Mesh(true), new Vec3(20000, 0, 0), 10), Is.EqualTo(0b1111u));
        Assert.That(set.Unlit(Mesh(false), new Vec3(20000, 0, 0), 10), Is.EqualTo(0b1111u));
    }

    [Test]
    public void NightLampsNeverTakeAFieldLightsPlace()
    {
        // one field light that reaches everywhere: with and without the night lamps, every draw keeps it and the effect slots
        var plain = FieldLightSet.Read(new[] { Point("0, 0, 0", "100000") });
        var lit = FieldLightSet.Read(new[] { Point("0, 0, 0", "100000") });
        NightLamps.Add(lit, Enumerable.Range(0, 12).Select(i => Lamp(1000 + i * 50)).ToArray());
        foreach (var lightable in new[] { true, false })
        foreach (var c in new[] { new Vec3(0, 0, 0), new Vec3(1200, 0, 0), new Vec3(50000, 0, 0) })
        {
            uint before = plain.Unlit(Mesh(lightable), c, 50), after = lit.Unlit(Mesh(lightable), c, 50);
            Assert.That(after & 1u, Is.EqualTo(before & 1u), $"{c} field light");
            Assert.That(after & ~((1u << 13) - 1), Is.EqualTo(before & ~((1u << 13) - 1)), $"{c} effect slots");
        }
        // with none added the masks are the field's own (the option off)
        Assert.That(plain.NightLights, Is.Zero);
    }

    /// <summary>The tracer lights a lamp with its <see cref="NightLamps.Lamp.Glow"/> and its cycle's parts with theirs; the
    /// raster's lamp is the one drawn. The pick ranks by the tracer's light and hands back the lamps as drawn.</summary>
    [Test]
    public void ForTracerLightsTheGlowAndThePickRanksByIt()
    {
        var part = new NightLamps.GlowCycle.Part(new[] { 0.5f, 0.5f, 0.5f }, 1f, null, 1f, Glow: new[] { 0.02f, 0.01f, 0f });
        var lamp = new NightLamps.Lamp(new Vec3(0, 0, 300), 400, Colour: new[] { 1f, 1f, 1f }, Size: 20, Emit: new[] { 0.5f, 0.5f, 0.5f }, Surface: 400,
            Cycle: new NightLamps.GlowCycle(new[] { part, part with { Weight = 2f } }, false), Glow: new[] { 0.02f, 0.01f, 0f });
        var t = NightLamps.ForTracer(lamp);
        // the glow on the lamps' footing: times DayLitScale / TracedScale
        float k = NightLamps.DayLitScale / NightLamps.TracedScale;
        Assert.That(t.Emit, Is.EqualTo(new[] { 0.02f * k, 0.01f * k, 0f }).Within(1e-6f));
        Assert.That(t.Cycle?.Parts.Select(p => p.Emit[0]), Is.EqualTo(new[] { 0.02f * k, 0.02f * k }).Within(1e-6f));
        Assert.That(NightLamps.TracerEmit(lamp), Is.EqualTo(t.Emit), "the pick's light is the tracer's");
        // a glow over the drawn emission's brightest channel stops there, its hue kept
        Assert.That(NightLamps.TracerEmit(lamp with { Glow = new[] { 0.4f, 0.2f, 0f } }), Is.EqualTo(new[] { 0.5f, 0.25f, 0f }).Within(1e-6f));
        Assert.That(NightLamps.TracerEmit(lamp with { Colour = null }), Is.SameAs(lamp.Emit), "a night lamp's is its drawn head");
        Assert.That(t.Cycle?.Parts[1].Weight, Is.EqualTo(2f));
        Assert.That(lamp.Emit[0], Is.EqualTo(0.5f), "the drawn lamp is untouched");
        Assert.That(NightLamps.ForTracer(lamp with { Glow = null }), Is.EqualTo(lamp with { Glow = null }));
        Assert.That(NightLamps.ForTracer(lamp with { Colour = null }), Is.EqualTo(lamp with { Colour = null }),
            "a night lamp keeps its drawn head");
        // a lamp drawn bright from a dim scene (its art mid grey) ranks under one drawn as bright from a white one
        var dimScene = lamp with { Cycle = null };
        var white = lamp with { Head = new Vec3(10, 0, 300), Cycle = null, Glow = new[] { 0.5f, 0.5f, 0.5f } };
        var pick = NightLamps.Traced(new FieldLightSet(), new[] { dimScene, white }, 1);
        Assert.That(pick.Single().Head.X, Is.EqualTo(10.0), "the white-scene lamp");
        Assert.That(pick.Single().Emit[0], Is.EqualTo(0.5f), "handed back as drawn");
    }

    /// <summary>Three glowing objects of the ice boss room (02200001_dg) as the field reads them: their lit parts' surface,
    /// what those parts show (Emit) and the light behind it (Glow). The drawn emission lit the tracer before; the aurora
    /// ribbons' faint grey, drawn as 0.009, stood for a scene 13 times darker, and its light was the room's brightest. Art
    /// near white keeps its drawn light (<see cref="NightLamps.TracerEmit"/>'s cap).</summary>
    [TestCase(86165.66f, 0.016f, 0.128f, 0.510f, 0.0155f, 0.1168f, 0.5004f, 174.8496, 174.8496, TestName = "Door: its white-blue art keeps its light")]
    [TestCase(18026680f, 0.009f, 0.009f, 0.009f, 0.0007f, 0.0007f, 0.0007f, 645.5329, 281.1652, TestName = "Aurora: faint grey art gives a faint light")]
    [TestCase(167202.9f, 0.130f, 0.131f, 0.146f, 0.0678f, 0.0683f, 0.0707f, 97.1308, 97.1308, TestName = "Trigger glow: its light-grey art keeps its light")]
    public void RealGlowsLightTheTracerByTheirGlow(float surface, float er, float eg, float eb, float gr, float gg, float gb,
        double drawn, double traced)
    {
        var lamp = new NightLamps.Lamp(default, 400, Colour: new[] { 1f, 1f, 1f }, Size: 100, Emit: new[] { er, eg, eb }, Surface: surface, Glow: new[] { gr, gg, gb });
        // energy = TracedScale x the brightest channel x the lit surface / 4 pi, in metres squared (0.01 m a unit)
        Assert.That(NightLamps.Emitter(lamp, 0.01, 1f).Value.Energy, Is.EqualTo(drawn).Within(1e-3), "as drawn");
        Assert.That(NightLamps.Emitter(NightLamps.ForTracer(lamp), 0.01, 1f).Value.Energy, Is.EqualTo(traced).Within(1e-3), "traced");
    }

    [Test]
    public void EmitterIsTheLitPartsSphereAtOneScale()
    {
        // lit parts 50 units (0.5 m) round, giving off (0.5, 0.25, 0) linear: energy = scale x 0.5 x 0.5^2 at one metre
        var lamp = new NightLamps.Lamp(default, 300, Size: 50, Emit: new[] { 0.5f, 0.25f, 0f });
        var t = NightLamps.Emitter(lamp, 0.01, 1f).Value;
        Assert.That(t.Energy, Is.EqualTo(NightLamps.TracedScale * 0.5 * 0.25).Within(1e-9));
        Assert.That(t.Colour, Is.EqualTo(new[] { 1f, 0.5f, 0f }));
        // the reach: where it falls to the floor, energy / d^2 = floor
        Assert.That(t.Range * 0.01, Is.EqualTo(Math.Sqrt(t.Energy / NightLamps.TracedFloor)).Within(1e-6));
        // the dimmer is a gamma value: the light takes it to the power 2.2
        Assert.That(NightLamps.Emitter(lamp, 0.01, 0.5f).Value.Energy, Is.EqualTo(t.Energy * Math.Pow(0.5, 2.2)).Within(1e-6));
        // twice the size: four times the energy (the same surface brightness over four times the area)
        Assert.That(NightLamps.Emitter(lamp with { Size = 100 }, 0.01, 1f).Value.Energy, Is.EqualTo(4 * t.Energy).Within(1e-6));
        // a faint lamp still reaches past its own parts
        Assert.That(NightLamps.Emitter(lamp with { Emit = new[] { 1e-6f, 0f, 0f } }, 0.01, 1f).Value.Range, Is.EqualTo(100).Within(1e-6));
        Assert.That(NightLamps.Emitter(lamp with { Emit = null }, 0.01, 1f), Is.Null);
        Assert.That(NightLamps.Emitter(lamp with { Size = 0 }, 0.01, 1f), Is.Null);
        Assert.That(NightLamps.Emitter(lamp, 0.01, 0f), Is.Null);
        // with the lit parts' own surface: the power of that surface (a sphere of r^2 = S / 4 pi), the sphere's size kept
        // for the reach; a post a quarter of the sphere's surface gives a quarter of its light
        double sphere = 4 * Math.PI * 50 * 50;
        var post = NightLamps.Emitter(lamp with { Surface = (float)(sphere / 4) }, 0.01, 1f).Value;
        Assert.That(post.Energy, Is.EqualTo(t.Energy / 4).Within(1e-4).Percent);
        Assert.That(NightLamps.Emitter(lamp with { Surface = (float)sphere }, 0.01, 1f).Value.Energy, Is.EqualTo(t.Energy).Within(1e-4).Percent);
        Assert.That(NightLamps.Emitter(lamp with { Size = 0, Surface = 1000 }, 0.01, 1f), Is.Null, "no sphere, no light");
    }
}
