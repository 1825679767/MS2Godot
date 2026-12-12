using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The raster's lamp lights (<see cref="LampGrid"/>): each ground point takes the lamps nearest to it, each lamp's
/// light is the path tracer's (<see cref="NightLamps.Emitter"/>, the engine's omni falloff), shut in by the lamp's own model,
/// and the field's draws then take none of the night lamp rows of the lamps the grid carries; the shader
/// (ms2_lamps.gdshaderinc) holds the same formula.</summary>
[DataFixture]
public class LampGridTests
{
    // a lamp 300 units up at (x, y) (z-up), lit parts 30 units round
    static NightLamps.Lamp Lamp(double x, double y = 0, float emit = 0.5f) =>
        new(new Vec3(x, y, 300), 400, Size: 30, Emit: new[] { emit, emit * 0.5f, 0f });

    // what the lamps a grid cell names give the ground (y 0, facing up) at (x, z), and what every lamp of the grid gives
    static (double Cell, double All) Ground(LampGrid g, double x, double z)
    {
        var p = new Vec3(x, 0, z);
        var up = new Vec3(0, 1, 0);
        double cell = g.CellAt(x, z).Sum(i => LampGrid.At(g.Lights[i], p, up).R);
        double all = g.Lights.Sum(l => LampGrid.At(l, p, up).R);
        return (cell, all);
    }

    [Test]
    public void EachPointTakesItsNearestLamps()
    {
        // fourteen equal lamps 100 apart on x: a point takes the twelve nearest, the nearest first
        var g = LampGrid.Build(Enumerable.Range(0, 14).Select(i => Lamp(i * 100)).ToList());
        Assert.That(LampGrid.Slots, Is.EqualTo(12));
        Assert.That(g.Lights, Has.Count.EqualTo(14));
        Assert.That(g.Dropped, Is.Zero);
        // (a cell is 100 across, so the two lamps on its edges tie at its nearest point and come first in either order)
        Assert.That(g.CellAt(10, 0), Is.EquivalentTo(Enumerable.Range(0, 12)));
        Assert.That(g.CellAt(10, 0).Take(2), Is.EquivalentTo(new[] { 0, 1 }));
        Assert.That(g.CellAt(1290, 0), Is.EquivalentTo(Enumerable.Range(2, 12)));
        Assert.That(g.CellAt(1290, 0).Take(2), Is.EquivalentTo(new[] { 12, 13 }));
        Assert.That(g.CellAt(210, 0).Take(2), Is.EquivalentTo(new[] { 2, 3 }));
        Assert.That(g.CellAt(210, 0), Has.Count.EqualTo(LampGrid.Slots));
        // y-up: the field's y is Godot's -z
        var h = LampGrid.Build(new() { Lamp(0, 0), Lamp(0, 1000) });
        Assert.That(h.CellAt(10, -990), Is.EqualTo(new[] { 1, 0 }));
        Assert.That(h.CellAt(10, 10), Is.EqualTo(new[] { 0, 1 }));
        // past every lamp's reach: none
        Assert.That(g.CellAt(1e6, 0), Is.Empty);
        // a brighter lamp a little farther beats a dim one
        var b = LampGrid.Build(new() { Lamp(0, emit: 0.01f), Lamp(150, emit: 0.5f) });
        Assert.That(b.CellAt(10, 0).First(), Is.EqualTo(1));
    }

    [Test]
    public void LampsWithoutAnEmissionAreLeftOutAndCounted()
    {
        var g = LampGrid.Build(new() { Lamp(0), new NightLamps.Lamp(new Vec3(100, 0, 300), 400), Lamp(0) with { Size = 0 } });
        Assert.That(g.Lights, Has.Count.EqualTo(1));
        Assert.That(g.Dropped, Is.EqualTo(2));
        Assert.That(LampGrid.Build(new()).CellAt(0, 0), Is.Empty);
    }

    [Test]
    public void LightIsTheTracersOmniLight()
    {
        // a faint lamp, so the tracer's reach (1/1024 of white) is inside the raster's: the two agree everywhere
        const double mpu = 0.01;
        var lamp = Lamp(0, emit: 0.001f);
        var pt = NightLamps.Emitter(lamp, mpu, 1f).Value;
        Assert.That(pt.Range, Is.LessThan(LampGrid.Reach));
        var l = LampGrid.Build(new() { lamp }).Lights.Single();
        Assert.That(l.Range, Is.EqualTo(pt.Range).Within(1e-3).Percent);
        var up = new Vec3(0, 1, 0);
        foreach (double x in new[] { 0.0, 100, 300, 600, 900, 1100, 1300 })
        {
            // the ground (y 0, Godot y-up) x away from below the lamp: irradiance E / d^2 (metres) x cos x the window
            double d = Math.Sqrt(x * x + 300 * 300), dm = d * mpu, rm = pt.Range * mpu;
            double win = d >= pt.Range ? 0 : Math.Pow(1 - Math.Pow(dm / rm, 4), 2);
            double want = pt.Energy * win * (300 / d) / (dm * dm);
            var got = LampGrid.At(l, new Vec3(x, 0, 0), up);
            Assert.That(got.R, Is.EqualTo(want * pt.Colour[0]).Within(1e-3).Percent.Or.EqualTo(0).Within(1e-12), $"red at {d:0}");
            Assert.That(got.G, Is.EqualTo(want * pt.Colour[1]).Within(1e-3).Percent.Or.EqualTo(0).Within(1e-12), $"green at {d:0}");
            Assert.That(got.B, Is.Zero);
        }
        // the light falls with distance, and is flat inside the lit parts' sphere
        Assert.That(LampGrid.At(l, new Vec3(0, 200, 0), up).R, Is.GreaterThan(LampGrid.At(l, new Vec3(0, 100, 0), up).R));
        Assert.That(LampGrid.At(l, new Vec3(0, 290, 0), up).R, Is.EqualTo(LampGrid.At(l, new Vec3(0, 280, 0), up).R).Within(1).Percent);
        // facing away: none
        Assert.That(LampGrid.At(l, new Vec3(0, 0, 0), new Vec3(0, -1, 0)).R, Is.Zero);
        // a bright lamp's reach stops at the raster's
        Assert.That(LampGrid.Build(new() { Lamp(0, emit: 5f) }).Lights.Single().Range, Is.EqualTo(LampGrid.Reach));
    }

    /// <summary>The tracer's engine light (FieldLights.PlaceTraced, set from <see cref="NightLamps.Omni"/>) and the grid's
    /// light are one: the same place, reach, size and decay, the grid's brightness the light's energy over metres per unit
    /// squared.</summary>
    [Test]
    public void LightIsWhatPlaceTracedSets()
    {
        foreach (double mpu in new[] { 0.01, 0.025, 1.0 })
        foreach (float emit in new[] { 0.001f, 0.2f, 5f })
        {
            var lamp = Lamp(120, -40, emit);
            var o = NightLamps.Omni(lamp, mpu, 1f).Value;
            var pt = NightLamps.Emitter(lamp, mpu, 1f).Value;
            Assert.That(o.Attenuation, Is.EqualTo(2f), "inverse square");
            Assert.That(o.Energy, Is.EqualTo((float)pt.Energy));
            Assert.That(o.Range, Is.EqualTo((float)pt.Range));
            Assert.That(o.Colour, Is.EqualTo(pt.Colour));
            Assert.That(o.At, Is.EqualTo(LampGrid.YUp(lamp.Head)));
            Assert.That(o.Size, Is.EqualTo(lamp.Size));
            var l = LampGrid.Build(new() { lamp }).Lights.Single();
            Assert.That(l.At, Is.EqualTo(o.At));
            Assert.That(l.Range, Is.EqualTo(Math.Min(o.Range, LampGrid.Reach)).Within(1e-4).Percent);
            Assert.That(l.Size, Is.EqualTo(o.Size));
            double k = o.Energy / (mpu * mpu);
            Assert.That(l.R, Is.EqualTo(o.Colour[0] * k).Within(1e-3).Percent, $"mpu {mpu} emit {emit}");
            Assert.That(l.G, Is.EqualTo(o.Colour[1] * k).Within(1e-3).Percent, $"mpu {mpu} emit {emit}");
            Assert.That(l.B, Is.EqualTo(o.Colour[2] * k).Within(1e-3).Percent.Or.EqualTo(0).Within(1e-12));
        }
        // PlaceTraced sets the engine light from those parameters and nothing else
        string lights = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldLights.cs"));
        foreach (var line in new[]
        {
            "static bool PlaceTraced(Node parent, ref Light3D node, NightLamps.TracedOmni t)",
            "o.LightSize = t.Size;",
            "o.OmniRange = t.Range;",
            "o.OmniAttenuation = t.Attenuation;",
            "o.GlobalPosition = new Vector3((float)t.At.X, (float)t.At.Y, (float)t.At.Z);",
            "o.LightColor = new Color(t.Colour[0], t.Colour[1], t.Colour[2]).LinearToSrgb();",
            "o.LightEnergy = t.Energy;",
            "PlaceTraced(parent, ref node, NightLamps.Omni(lamp, t))",
        })
            Assert.That(lights, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
    }

    /// <summary>A lamp's own model shuts its light in (<see cref="LampGrid.Sight"/>): a head boxed on five sides lights the
    /// ground through the open side, much less to the sides and none behind.</summary>
    [Test]
    public void ALampsOwnModelShutsItsLightIn()
    {
        var head = new Vec3(0, 0, 300);
        // a box 100 units round the head (field z-up), open toward +x
        var tris = new System.Collections.Generic.List<float>();
        void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
        {
            foreach (var v in new[] { a, b, c, a, c, d }) { tris.Add((float)v.X); tris.Add((float)v.Y); tris.Add((float)v.Z); }
        }
        Vec3 P(double x, double y, double z) => new(x * 50, y * 50, 300 + z * 50);
        Quad(P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1));   // -x
        Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1));   // -y
        Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1));       // +y
        Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1));   // bottom
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1));       // top
        var sight = LampGrid.Sight(head, tris.ToArray());
        Assert.That(sight, Has.Length.EqualTo(4));
        Assert.That(sight[0], Is.EqualTo(1f / 6).Within(0.03), "about a sixth of the directions open");
        Assert.That(LampGrid.Sight(head, Array.Empty<float>()), Is.Null, "nothing round it: open every way");
        var open = LampGrid.Build(new() { Lamp(0) }).Lights.Single();
        var boxed = LampGrid.Build(new() { Lamp(0) with { Sight = sight } }).Lights.Single();
        // walls 400 units off each side (y-up: field x is x, field y is -z), each facing the lamp
        double Wall(LampGrid.Light l, double fx, double fy) =>
            LampGrid.At(l, LampGrid.YUp(new Vec3(fx, fy, 300)), LampGrid.YUp(new Vec3(-Math.Sign(fx), -Math.Sign(fy), 0))).R;
        double front = Wall(boxed, 400, 0), side = Wall(boxed, 0, 400), back = Wall(boxed, -400, 0);
        Assert.That(front, Is.GreaterThan(3 * side), "out of the open side");
        Assert.That(side, Is.GreaterThan(0).And.LessThan(0.25 * Wall(open, 0, 400)));
        Assert.That(back, Is.Zero, "behind the box: none");
        Assert.That(front, Is.LessThan(Wall(open, 400, 0)));
    }

    /// <summary>A cell keeps every lamp reaching it while they fit its slots, so the ground's light has no step at the cell
    /// edges; past the slots the census counts the cells that leave a share of the light out.</summary>
    [Test]
    public void GroundHasNoStepAtCellEdges()
    {
        // five lamps 120 apart round a plaza: a ground line through it, just either side of each cell edge
        var cluster = new[] { (0, 0), (120, 0), (-120, 0), (0, 120), (60, -100) }
            .Select(p => Lamp(p.Item1, p.Item2) with { Drop = 300 }).ToList();
        var g = LampGrid.Build(cluster);
        Assert.That(g.Overflow, Is.Zero);
        Assert.That(g.WorstMissing, Is.Zero);
        Assert.That(g.Rest, Is.Empty);
        int edges = 0;
        for (double x = g.X0 + g.Cell; x < g.X0 + g.Nx * g.Cell; x += g.Cell)
        {
            var (a, all) = Ground(g, x - 0.01, 37);
            var (b, _) = Ground(g, x + 0.01, 37);
            if (all <= 0) continue;
            Assert.That(Math.Abs(a - b) / all, Is.LessThan(0.01), $"step at x {x:0}");
            Assert.That(a, Is.EqualTo(all).Within(1e-4).Percent);
            edges++;
        }
        Assert.That(edges, Is.GreaterThan(10));
        // a dense block of twenty lamps 60 apart: the cells keep twelve, and the census finds the ones that leave light out
        var dense = Enumerable.Range(0, 20).Select(i => Lamp(i % 5 * 60, i / 5 * 60) with { Drop = 300 }).ToList();
        var d = LampGrid.Build(dense);
        Assert.That(d.Overflow, Is.GreaterThan(0));
        Assert.That(d.WorstMissing, Is.GreaterThan(LampGrid.OverflowShare));
        Assert.That(d.Visible, Is.InRange(0, d.Overflow));
        // what a full cell leaves out comes back on the ground at its points: kept plus rest is every lamp's light there,
        // the same from either side of an edge, and a cell with a free slot holds none
        const int nodes = LampGrid.RestNodes;
        Assert.That(d.Rest, Has.Length.EqualTo(d.Nx * d.Nz * nodes * nodes * 3));
        int full = 0;
        for (int cz = 0; cz < d.Nz; cz++)
        for (int cx = 0; cx < d.Nx; cx++)
        {
            var kept = d.CellAt(d.X0 + (cx + 0.5) * d.Cell, d.Z0 + (cz + 0.5) * d.Cell);
            if (kept.Count == LampGrid.Slots) full++;
            for (int j = 0; j < nodes; j++)
            for (int k = 0; k < nodes; k++)
            {
                float rest = d.Rest[((cz * nodes + j) * d.Nx * nodes + cx * nodes + k) * 3];
                if (kept.Count < LampGrid.Slots)
                {
                    Assert.That(rest, Is.Zero, $"cell {cx},{cz}");
                    continue;
                }
                double x = d.X0 + (cx + k / (nodes - 1.0)) * d.Cell, z = d.Z0 + (cz + j / (nodes - 1.0)) * d.Cell;
                double all = d.Lights.Sum(l => LampGrid.Ground(l, x, z).R);
                double sum = kept.Sum(i => LampGrid.Ground(d.Lights[i], x, z).R) + rest;
                Assert.That(sum, Is.EqualTo(all).Within(1e-3).Percent, $"cell {cx},{cz} point {k},{j}");
                // RestAt takes the point itself there (a hair inside the cell)
                double ix = Math.Clamp(x, d.X0 + cx * d.Cell + 1e-3, d.X0 + (cx + 1) * d.Cell - 1e-3);
                double iz = Math.Clamp(z, d.Z0 + cz * d.Cell + 1e-3, d.Z0 + (cz + 1) * d.Cell - 1e-3);
                Assert.That(d.RestAt(ix, iz).R, Is.EqualTo(rest).Within(0.5).Percent.Or.EqualTo(rest).Within(1e-6));
            }
        }
        Assert.That(full, Is.GreaterThan(0));
        // a seam shows by display steps: none where the light is past white either way, one or more on a dark surface
        Assert.That(LampGrid.Steps(100f, 80f), Is.Zero);
        Assert.That(LampGrid.Steps(0.0004f, 0.0003f), Is.GreaterThanOrEqualTo(0.3f).And.LessThan(1f));
        Assert.That(LampGrid.Steps(0.01f, 0.009f), Is.GreaterThan(1f));
    }

    /// <summary>Past its slots a crowded cell gives the lamps it leaves out back from <see cref="LampGrid.Rest"/>, and the next
    /// cell may hold the same lamp exactly: on the ground the light must not step at the line between them. Low lamps close
    /// together peak sharply under their heads, the worst case for points taken between.</summary>
    [Test]
    public void LeftOutLightHasNoStepAtCellEdges()
    {
        // twenty-five lamps 70 apart, heads 50 over the ground, lit parts 8 round: every cell near the middle is full
        var low = Enumerable.Range(0, 25).Select(i => new NightLamps.Lamp(new Vec3(i % 5 * 70, i / 5 * 70, 50), 400, Size: 8,
            Emit: new[] { 0.02f, 0.02f, 0.02f }) with { Drop = 50 }).ToList();
        var g = LampGrid.Build(low);
        Assert.That(g.Overflow, Is.GreaterThan(4), "the case needs cells that leave lamps out");
        // what the ground shows at (x, z): the cell's lamps plus its left-out light, and the light of every lamp
        (double Shown, double All) At(double x, double z)
        {
            double shown = g.CellAt(x, z).Sum(i => LampGrid.Ground(g.Lights[i], x, z).R) + g.RestAt(x, z).R;
            return (shown, g.Lights.Sum(l => LampGrid.Ground(l, x, z).R));
        }
        static double Apart(double a, double b) => Math.Max(LampGrid.Steps((float)a, (float)b), LampGrid.Steps((float)b, (float)a));
        // a half unit either side of every cell line crossing the lamps, every 2 units along it: the step the shown light
        // takes there past the step of the full light, in display steps at the albedo where it is most
        double worst = 0, wx = 0, wz = 0;
        int lines = 0;
        for (int axis = 0; axis < 2; axis++)
        for (int e = 1; e < (axis == 0 ? g.Nx : g.Nz); e++)
        {
            double at = (axis == 0 ? g.X0 : g.Z0) + e * g.Cell;
            if (axis == 0 ? at < -50 || at > 330 : at < -330 || at > 50) continue;
            lines++;
            for (double t = -50; t <= 330; t += 2)
            {
                var (sa, fa) = axis == 0 ? At(at - 0.5, -t) : At(t, at - 0.5);
                var (sb, fb) = axis == 0 ? At(at + 0.5, -t) : At(t, at + 0.5);
                double step = Apart(sa, sb) - Apart(fa, fb);
                if (step > worst) (worst, wx, wz) = (step, axis == 0 ? at : t, axis == 0 ? -t : at);
            }
        }
        TestContext.Out.WriteLine($"cell {g.Cell} {g.Nx}x{g.Nz} overflow {g.Overflow} lines {lines} worst {worst:0.00} steps at {wx:0},{wz:0} light {At(wx, wz)}");
        Assert.That(lines, Is.GreaterThan(4));
        Assert.That(worst, Is.LessThan(1.0), $"a seam of {worst:0.00} display steps at {wx:0},{wz:0}");
    }

    [Test]
    public void ASignalsLightIsTheLensItShows()
    {
        // a signal's red lens lit 0-1 s and 2-4 s of a 4 s loop, its green one dark (the material's alpha 0)
        static AlphaAnim Blink() => new() { KeyType = 1, Times = new[] { 0f, 1f, 1.001f, 2f, 2.001f, 4f },
            Values = new[] { 1f, 1f, 0f, 0f, 1f, 1f }, Start = 0, Stop = 4, Frequency = 1 };
        float[] red = { 0.9f, 0.05f, 0.05f }, green = { 0.05f, 0.8f, 0.1f };
        NightLamps.Lamp Signal(double x, bool frozen) => new(new Vec3(x, 0, 300), 400, new[] { 1f, 1f, 1f }, 30,
            new[] { (red[0] + green[0]) / 2, (red[1] + green[1]) / 2, (red[2] + green[2]) / 2 },
            NightLamps.GlowCycle.Of(new NightLamps.GlowCycle.Part[] { new(red, 1f, Blink(), 1f), new(green, 1f, null, 0f) }, frozen));
        var g = LampGrid.Build(new() { Lamp(0), Signal(200, false), Signal(400, true) }, frozenAt: 1.5f);
        Assert.That(g.Cycling, Is.EqualTo(new[] { 1 }), "the static entity's signal holds; the other follows the scene time");
        var full = NightLamps.Emitter(g.Lamps[1], 1.0, 1f).Value;
        Assert.That(g.Lights[1].Range, Is.EqualTo((float)Math.Min(full.Range, LampGrid.Reach)), "it reaches as far as with every lens lit");
        Assert.That(g.Lights[2].R + g.Lights[2].G + g.Lights[2].B, Is.Zero, "held while every lens is dark: no light");
        Assert.That(g.CycleAt(1, 1.5f), Is.EqualTo((0f, 0f, 0f)));
        // lit: the red lens alone over both lenses' surface, the tracer's energy of it (FieldLights.CycleLamp's)
        var c = new float[3];
        double e = NightLamps.Power(new[] { red[0] / 2, red[1] / 2, red[2] / 2 }, g.Lamps[1].LitSurface, 1.0, 1f, NightLamps.TracedScale, c);
        var (r, gr, b) = g.CycleAt(1, 0.5f);
        Assert.That(new[] { r, gr, b }, Is.EqualTo(new[] { c[0] * e, c[1] * e, c[2] * e }).Within(1e-3).Percent);
        Assert.That(r, Is.GreaterThan(10 * gr), "the red lens's colour, not every lens's mix");
    }

    /// <summary>A signal's light stands at the lens it shows lit, outside the lens, not at the signal's head inside the
    /// housing: red's at red time, green's at green time, in the grid's table and in the tracer's light, both from
    /// <see cref="NightLamps.GlowCycle.LightAt"/>, which FieldLights.CycleLamp moves the traced light to.</summary>
    [Test]
    public void ASignalsLightFollowsTheLitLens()
    {
        // red lit 0-1 s of a 4 s loop, green lit 1-4 s; each lens's light 10 units in front of it (y -), the head behind
        static AlphaAnim Lit(float a, float b) => new() { KeyType = 1, Times = new[] { 0f, 1f, 1.001f, 4f },
            Values = new[] { a, a, b, b }, Start = 0, Stop = 4, Frequency = 1 };
        float[] red = { 0.9f, 0.05f, 0.05f }, green = { 0.05f, 0.8f, 0.1f };
        Vec3 redAt = new(200, -10, 330), greenAt = new(200, -10, 290);
        var cycle = NightLamps.GlowCycle.Of(new NightLamps.GlowCycle.Part[]
        {
            new(red, 1f, Lit(1, 0), 1f, redAt, 6f), new(green, 1f, Lit(0, 1), 1f, greenAt, 4f),
        }, false);
        Assert.That(cycle.LightAt(0.5f, out var at, out float size), Is.True);
        Assert.That((at, size), Is.EqualTo((redAt, 6f)), "red time: the red lens's light");
        Assert.That(cycle.LightAt(2f, out at, out size), Is.True);
        Assert.That((at, size), Is.EqualTo((greenAt, 4f)), "green time: the green lens's light");
        var dark = NightLamps.GlowCycle.Of(new NightLamps.GlowCycle.Part[] { new(red, 1f, Lit(0, 0), 1f, redAt, 6f) }, false);
        Assert.That(dark.LightAt(0.5f, out _, out _), Is.False, "no lens lit: no place (the light is dark)");
        var signal = new NightLamps.Lamp(new Vec3(200, 0, 310), 400, new[] { 1f, 1f, 1f }, 30,
            new[] { (red[0] + green[0]) / 2, (red[1] + green[1]) / 2, (red[2] + green[2]) / 2 }, cycle);
        var g = LampGrid.Build(new() { Lamp(0), signal });
        Assert.That(g.Cycling, Is.EqualTo(new[] { 1 }));
        Assert.That(g.Lights[1].At, Is.EqualTo(LampGrid.YUp(redAt)), "built at time 0: the red lens");
        Assert.That(g.Lights[1].Size, Is.EqualTo(6f));
        Assert.That(g.LensAt(1, 2f, out var lens, out size), Is.True);
        Assert.That((lens, size), Is.EqualTo((LampGrid.YUp(greenAt), 4f)), "the raster's light moves to the green lens");
        Assert.That(g.CycleAt(1, 2f).G, Is.GreaterThan(5 * g.CycleAt(1, 2f).R), "in green");
        // the cells take it wherever either lens's light reaches: the cell under the green lens names it
        var under = LampGrid.YUp(greenAt);
        Assert.That(g.CellAt(under.X, under.Z), Does.Contain(1));
        // the housing behind the lenses (y 0 to 40, wide and tall round them) shuts in each lens's raster light as seen
        // from that lens: nothing behind it, the ground in front as without it
        var housing = Box(100, 0, 200, 300, 40, 420);
        var housed = NightLamps.GlowCycle.Of(cycle.Parts.Select(p => p with { Sight = LampGrid.Sight(p.At, housing) }).ToArray(), false);
        var hg = LampGrid.Build(new() { Lamp(0), signal with { Cycle = housed } });
        Assert.That(hg.Shut, Is.EqualTo(1), "the signal is shut in by its housing");
        Vec3 behind = LampGrid.YUp(new Vec3(200, 150, 330)), facing = LampGrid.YUp(new Vec3(0, -1, 0));
        Vec3 front = LampGrid.YUp(new Vec3(200, -150, 330)), back = LampGrid.YUp(new Vec3(0, 1, 0));
        Assert.That(LampGrid.At(g.Lights[1], behind, facing).R, Is.GreaterThan(0), "without the housing's sight: light behind it");
        Assert.That(LampGrid.At(hg.Lights[1], behind, facing).R, Is.Zero, "red time: none behind the housing");
        Assert.That(LampGrid.At(hg.Lights[1], front, back).R, Is.EqualTo(LampGrid.At(g.Lights[1], front, back).R).Within(1e-6),
            "red time: the ground in front as without it");
        Span<float> seen = stackalloc float[4];
        Assert.That(hg.LensAt(1, 2f, out lens, out _, seen), Is.True);
        var greenLit = hg.Lights[1] with { At = lens, V0 = seen[0], Vx = seen[1], Vy = seen[2], Vz = seen[3] };
        Assert.That(seen[0], Is.EqualTo(housed.Parts[1].Sight[0]), "green time: the green lens's sight");
        Assert.That(LampGrid.At(greenLit, behind, facing).G, Is.Zero, "green time: none behind the housing");
        // the tracer's light is moved there by the same call, and nothing else places it
        string lights = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldLights.cs"));
        foreach (var line in new[]
        {
            "if (energy <= 0 || !cycle.LightAt(t, out var lens, out float size)) return;",
            "var at = LampGrid.YUp(lens);",
            "node.GlobalPosition = new Vector3(place.X, place.Y, place.Z);",
            "node.LightSize = size;",
            "if (grid.LensAt(i, time, out var at, out float size, v))",
            "now = now with { At = at, Size = size, V0 = v[0], Vx = v[1], Vy = v[2], Vz = v[3] };",
            "lampTable.SetPixel(i, 2, new Color(now.V0, now.Vx, now.Vy, now.Vz));",
        })
            Assert.That(lights, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
        // the game builds each lens's sight from that lens's own light place, against the model's unlit parts (raster only)
        string builder = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldBuilder.cs"));
        foreach (var line in new[]
        {
            "var occ = traced ? null : Occluders(me, xf, lightPart);",
            "var lensAt = NightLamps.GlowCycle.Lens(Triangles(m, w), new Vec3(c.X, c.Y, c.Z), lensSize,",
            "Sight = occ == null ? null : LampGrid.Sight(lensAt, occ)",
        })
            Assert.That(builder, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
    }

    /// <summary>Where a cycling object's lit part's light stands (<see cref="NightLamps.GlowCycle.Lens"/>): a closed part (a
    /// cube off the housing, its normals cancelling) keeps it at its centre; an open lens pushes it out past its
    /// surface, away from the housing.</summary>
    [Test]
    public void AClosedLitPartKeepsItsLightAtItsCentre()
    {
        var centre = new Vec3(50, 20, 300);
        var cube = Box(40, 10, 290, 60, 30, 310);
        // the housing off the part's centre (+y): a push away from it would move the light to y = 0
        Assert.That(NightLamps.GlowCycle.Lens(cube, centre, 10f, new Vec3(50, 100, 300), out bool open), Is.EqualTo(centre));
        Assert.That(open, Is.False, "closed");
        // the cube's front face alone (facing -y), the housing behind it (+y): pushed out to the front by the face plus the size
        var lens = new List<float>();
        for (int i = 0; i + 8 < cube.Length; i += 9)
            if (cube[i + 1] == 10 && cube[i + 4] == 10 && cube[i + 7] == 10) lens.AddRange(cube.Skip(i).Take(9));
        Assert.That(lens, Has.Count.EqualTo(18));
        var at = NightLamps.GlowCycle.Lens(lens.ToArray(), centre, 10f, new Vec3(50, 100, 300), out open);
        Assert.That(open, Is.True, "open");
        Assert.That(at.X, Is.EqualTo(50).Within(1e-6));
        Assert.That(at.Y, Is.EqualTo(0).Within(1e-6), "the centre's y 20, less the face's 10 in front of it and the size's 10");
        Assert.That(at.Z, Is.EqualTo(300).Within(1e-6));
    }

    // a closed box (field z-up, nine floats a triangle), every face wound outward
    static float[] Box(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        var t = new List<float>();
        var mid = new Vec3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
        void Tri(Vec3 a, Vec3 b, Vec3 c)
        {
            var u = b - a; var v = c - a;
            var n = new Vec3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);
            var o = (a + b + c) * (1.0 / 3) - mid;
            foreach (var p in n.X * o.X + n.Y * o.Y + n.Z * o.Z >= 0 ? new[] { a, b, c } : new[] { a, c, b })
            { t.Add((float)p.X); t.Add((float)p.Y); t.Add((float)p.Z); }
        }
        void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d) { Tri(a, b, c); Tri(a, c, d); }
        Vec3 P(int i, int j, int k) => new(i == 0 ? x0 : x1, j == 0 ? y0 : y1, k == 0 ? z0 : z1);
        Quad(P(0, 0, 0), P(0, 1, 0), P(0, 1, 1), P(0, 0, 1)); Quad(P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1));
        Quad(P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1)); Quad(P(0, 1, 0), P(1, 1, 0), P(1, 1, 1), P(0, 1, 1));
        Quad(P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0)); Quad(P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1));
        return t.ToArray();
    }

    [Test]
    public void FieldDrawsTakeNoNightRowOfALampTheGridCarries()
    {
        var mesh = new FieldEntity { Raw = new XEntity { Id = "r", ModelName = "mesh" }, Flat = new FlatModel { Name = "mesh" } };
        mesh.Flat.Mixins.Add("Mesh"); mesh.Flat.Mixins.Add("Lightable");
        mesh.Flat.Props["MaxPointLights"] = "3"; mesh.Flat.Props["MaxSpotLights"] = "2";
        var set = new FieldLightSet();
        // a lamp with a known emission (the grid carries it) and one without (left out of the grid: it keeps its row)
        var carried = Lamp(0);
        var bare = new NightLamps.Lamp(new Vec3(300, 0, 300), 400);
        NightLamps.Add(set, new[] { carried, bare });
        int first = set.Lights.Count - set.NightLights;
        uint carriedRow = 1u << (first + set.RowLamps.IndexOf(carried)), bareRow = 1u << (first + set.RowLamps.IndexOf(bare));
        var c = new Vec3(150, 0, 0);
        uint at = set.Unlit(mesh, c, 50);
        Assert.That(at & (carriedRow | bareRow), Is.Zero, "without the grid both lamps' rows light the draw");
        var grid = LampGrid.Build(new() { carried, bare });
        Assert.That(grid.Dropped, Is.EqualTo(1));
        set.GridRows = grid.RowsOf(set);
        Assert.That(set.GridRows, Is.EqualTo(carriedRow));
        uint withGrid = set.Unlit(mesh, c, 50);
        Assert.That(withGrid & carriedRow, Is.Not.Zero, "the grid's lamp lights the draw by the grid");
        Assert.That(withGrid & bareRow, Is.Zero, "the lamp the grid drops keeps its row: no light lost");
        Assert.That(withGrid & ~carriedRow, Is.EqualTo(at & ~carriedRow), "every other row as it was");
    }

    /// <summary>ms2_lamps.gdshaderinc's ms2_lamp_at is <see cref="LampGrid.At"/>, its globals are declared in project.godot,
    /// and field_lit adds the lamps' light: edit the shader and <see cref="LampGrid.At"/> together.</summary>
    [Test]
    public void ShaderHoldsTheSameFormula()
    {
        string inc = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "ms2_lamps.gdshaderinc"));
        foreach (var line in new[]
        {
            "float d2 = dot(to, to), r2 = a.w * a.w;",
            "if (d2 >= r2) { return vec3(0.0); }",
            "float x = d2 / r2, w = 1.0 - x * x;",
            "float d = max(sqrt(d2), 1e-6);",
            "float ndl = max(dot(to, n), 0.0) / d;",
            "float seen = clamp(v.x - dot(v.yzw, to) / d, 0.0, 1.0);",
            "return b.rgb * (seen * w * w * ndl / max(d2, b.w * b.w));",
            "ivec2 t = ivec2(c.x * 3, c.y);",
            $"for (int k = 0; k < {LampGrid.Slots}; k++) {{",
            "if (k > 0 && (k & 3) == 0) { ids = texelFetch(ms2_lamp_grid, t + ivec2(k >> 2, 0), 0) * 255.0; }",
            "int id = int(ids[k & 3] + 0.5) - 1;",
            "texelFetch(ms2_lamp_table, ivec2(id, 2), 0), p, n);",
            "if (id < 0) { return sum * ms2_lamp_dim; }",
            // LampGrid.RestAt: the cell's block of RestNodes x RestNodes texels, filtered between them
            "global uniform sampler2D ms2_lamp_rest : filter_linear;",
            $"vec2 rest_size = vec2(float(size.x / 3 * {LampGrid.RestNodes}), float(size.y * {LampGrid.RestNodes}));",
            $"vec3 rest = textureLod(ms2_lamp_rest, (vec2(c) * {LampGrid.RestNodes}.0 + 0.5 + (g - vec2(c)) * {LampGrid.RestNodes - 1}.0) / rest_size, 0.0).rgb;",
            "return (sum + rest * clamp(n.y, 0.0, 1.0)) * ms2_lamp_dim;",
        })
            Assert.That(inc, Does.Contain(FieldLightShaderMirrorTests.Flat(line)));
        string project = FieldLightShaderMirrorTests.GameFile("project.godot");
        foreach (var (type, g) in new[] { ("sampler2D", "ms2_lamp_table"), ("sampler2D", "ms2_lamp_grid"), ("sampler2D", "ms2_lamp_rest"), ("vec3", "ms2_lamp_cells"), ("float", "ms2_lamp_dim") })
        {
            Assert.That(inc, Does.Contain($"global uniform {type} {g}"), g);
            Assert.That(project, Does.Contain($"\n{g}={{"), $"{g} in project.godot");
        }
        // the grid's image: three texels (twelve bytes) a cell; the table three rows
        Assert.That(LampGrid.Slots, Is.EqualTo(12));
        string lights = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldLights.cs"));
        Assert.That(lights, Does.Contain("Image.CreateFromData(grid.Nx * LampGrid.Slots / 4, grid.Nz, false, Image.Format.Rgba8, grid.Cells)"));
        Assert.That(lights, Does.Contain("Image.CreateFromData(n, 3, false, Image.Format.Rgbaf, bytes)"));
        Assert.That(lights, Does.Contain("Image.CreateFromData(grid.Nx * LampGrid.RestNodes, grid.Nz * LampGrid.RestNodes, false, Image.Format.Rgbah, restBytes)"));
        string field = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "field_lit.gdshader"));
        Assert.That(field, Does.Contain("#include \"res://shaders/ms2_lamps.gdshaderinc\""));
        Assert.That(field, Does.Contain("vec3 lamp = ms2_lamps(world_pos, normalize(world_normal));"));
    }
}
