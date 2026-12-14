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
        // twenty-six equal lamps 50 apart on x: a point takes the twenty-four nearest, the nearest first
        var g = LampGrid.Build(Enumerable.Range(0, 26).Select(i => Lamp(i * 50)).ToList());
        Assert.That(LampGrid.Slots, Is.EqualTo(24));
        Assert.That(g.Lights, Has.Count.EqualTo(26));
        Assert.That(g.Dropped, Is.Zero);
        // (a cell is 100 across, so the lamps on its edges and middle tie at its nearest point and come first in any order)
        Assert.That(g.CellAt(10, 0), Is.EquivalentTo(Enumerable.Range(0, 24)));
        Assert.That(g.CellAt(10, 0).Take(3), Is.EquivalentTo(new[] { 0, 1, 2 }));
        Assert.That(g.CellAt(1240, 0), Is.EquivalentTo(Enumerable.Range(2, 24)));
        Assert.That(g.CellAt(1240, 0).Take(2), Is.EquivalentTo(new[] { 24, 25 }));
        Assert.That(g.CellAt(210, 0).Take(3), Is.EquivalentTo(new[] { 4, 5, 6 }));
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

    /// <summary>A placement turns a lamp's sight with its model (<see cref="LampGrid.Turned"/>; sights y-up, bases z-up rows):
    /// a quarter turn about the up axis turns the open side from the model's +x to the field's +y, a mirrored placement
    /// mirrors it, and a tilted, scaled one turns it as the tilt alone (the basis made orthonormal first).</summary>
    [Test]
    public void APlacementTurnsTheSight()
    {
        static void Near(float[] got, float[] want, double within)
        {
            Assert.That(got, Has.Length.EqualTo(4));
            for (int i = 0; i < 4; i++) Assert.That(got[i], Is.EqualTo(want[i]).Within(within), $"component {i}");
        }
        var quarter = new System.Numerics.Matrix4x4(0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        // open toward the model's +x (y-up x): after the turn toward the field's +y (y-up -z)
        Near(LampGrid.Turned(new[] { 0.5f, 0.6f, 0f, 0f }, quarter), new[] { 0.5f, 0f, 0f, -0.6f }, 1e-5);
        var mirror = System.Numerics.Matrix4x4.CreateScale(-1, 1, 1);
        Near(LampGrid.Turned(new[] { 0.5f, 0.6f, 0.1f, 0.2f }, mirror), new[] { 0.5f, -0.6f, 0.1f, 0.2f }, 1e-5);
        // looking down (y-up -y), tilted 30 degrees about x and scaled 1.5: down is now (0, 0.5, -0.866) z-up
        var tilt = System.Numerics.Matrix4x4.CreateScale(1.5f) * System.Numerics.Matrix4x4.CreateRotationX(MathF.PI / 6);
        Near(LampGrid.Turned(new[] { 0.5f, 0f, -0.6f, 0f }, tilt), new[] { 0.5f, 0f, -0.6f * 0.866f, -0.6f * 0.5f }, 0.02);
        Assert.That(LampGrid.Turned(null, quarter), Is.Null);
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
        Assert.That(g.Packed, Is.Empty);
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
        // a dense block of thirty lamps 60 apart: the cells keep twenty-four, and the census finds the ones that leave light out
        var dense = Enumerable.Range(0, 30).Select(i => Lamp(i % 6 * 60, i / 6 * 60) with { Drop = 300 }).ToList();
        var d = LampGrid.Build(dense);
        Assert.That(d.Overflow, Is.GreaterThan(0));
        Assert.That(d.WorstMissing, Is.GreaterThan(LampGrid.OverflowShare));
        Assert.That(d.Visible, Is.InRange(0, d.Overflow));
        // what a cell leaves out comes back on the ground at its points: at each, the lamps it names by their share there
        // plus the rest is every lamp's light (to the rest's shared exponent), the same in every cell the point lies on
        const int q = LampGrid.RestNodes - 1;
        Assert.That((d.Wx, d.Wz), Is.EqualTo((d.Nx * q + 1, d.Nz * q + 1)));
        Assert.That(d.Packed, Has.Length.EqualTo(d.Wx * d.Wz * d.Ny));
        Assert.That(d.Packed, Has.Length.EqualTo(d.Wx * d.Wz * d.Ny));
        Assert.That(d.Masks, Has.Length.EqualTo(d.Cells.Length));
        int ground = Array.IndexOf(d.Layers, 0f);
        Assert.That(ground, Is.GreaterThanOrEqualTo(0), "a layer lies on the lamps' floor");
        Assert.That(d.LayerOf(0), Is.EqualTo(ground));
        int full = 0, faded = 0;
        var up = new Vec3(0, 1, 0);
        for (int cz = 0; cz < d.Nz; cz++)
        for (int cx = 0; cx < d.Nx; cx++)
        {
            var kept = d.CellAt(d.X0 + (cx + 0.5) * d.Cell, d.Z0 + (cz + 0.5) * d.Cell);
            if (kept.Count == LampGrid.Slots) full++;
            for (int s = 0; s < kept.Count; s++) if (d.Masks[(cz * d.Nx + cx) * LampGrid.Slots + s] != 255) faded++;
            for (int j = 0; j <= q; j++)
            for (int k = 0; k <= q; k++)
            {
                int gx = cx * q + k, gz = cz * q + j;
                float rest = d.RestPoint(gx, gz, ground).R;
                double x = d.X0 + gx * (double)d.Cell / q, z = d.Z0 + gz * (double)d.Cell / q;
                var p = new Vec3(x, 0, z);
                double all = d.Lights.Sum(l => LampGrid.At(l, p, up).R);
                double shown = d.Shown(cx, cz, p, up).R;
                Assert.That(shown, Is.EqualTo(all).Within(0.2).Percent.Or.EqualTo(all).Within(1e-9), $"cell {cx},{cz} point {k},{j}");
                Assert.That(d.RestAt(x, 0, z).R, Is.EqualTo(rest).Within(1e-3).Percent.Or.EqualTo(rest).Within(1e-9));
            }
        }
        Assert.That(faded, Is.GreaterThan(0), "a lamp one cell names and the next leaves out fades toward their edge");
        Assert.That(full, Is.GreaterThan(0));
        // a seam shows by display steps: none where the light is past white either way, one or more on a dark surface
        Assert.That(LampGrid.Steps(100f, 80f), Is.Zero);
        Assert.That(LampGrid.Steps(0.0004f, 0.0003f), Is.GreaterThanOrEqualTo(0.3f).And.LessThan(1f));
        Assert.That(LampGrid.Steps(0.01f, 0.009f), Is.GreaterThan(1f));
    }

    /// <summary>No cell edge shows: at every edge between two cells, at points along it, at every named lamp's base height and
    /// over it, facing up, sideways, tilted and down, the two cells give the same light to under a display step
    /// (<see cref="LampGrid.Seams"/>), in the crowds that leave lamps out: a block of low lamps close together (sharp pools),
    /// a plaza of twenty, a tower of floors over each other (the floors' lamps share cells), traffic signals among them
    /// (cycling: no rest) and lamps their own models shut in.</summary>
    [Test]
    public void NoCellEdgeShowsASeam()
    {
        static NightLamps.Lamp Low(double x, double y, double head = 50, double drop = 50) => new NightLamps.Lamp(
            new Vec3(x, y, head), 400, Size: 8, Emit: new[] { 0.02f, 0.02f, 0.02f }) with { Drop = (float)drop };
        static AlphaAnim Blink() => new() { KeyType = 1, Times = new[] { 0f, 1f, 1.001f, 2f, 2.001f, 4f },
            Values = new[] { 1f, 1f, 0f, 0f, 1f, 1f }, Start = 0, Stop = 4, Frequency = 1 };
        static NightLamps.Lamp Signal(double x, double y) => new NightLamps.Lamp(new Vec3(x, y, 120), 400, new[] { 1f, 1f, 1f }, 10,
            new[] { 0.3f, 0.2f, 0.05f }, NightLamps.GlowCycle.Of(new NightLamps.GlowCycle.Part[] {
                new(new[] { 0.9f, 0.05f, 0.05f }, 1f, Blink(), 1f), new(new[] { 0.05f, 0.8f, 0.1f }, 1f, null, 0f) }, false)) with { Drop = 120 };
        var shut = new[] { 0.6f, 0f, 0.9f, 0f };   // its own model shuts the light in below: lights the sides
        var crowds = new (string Name, List<NightLamps.Lamp> Lamps)[]
        {
            ("low block", Enumerable.Range(0, 30).Select(i => Low(i % 6 * 70, i / 6 * 70)).ToList()),
            ("plaza", Enumerable.Range(0, 30).Select(i => Lamp(i % 6 * 60, i / 6 * 60) with { Drop = 300 }).ToList()),
            ("tower", Enumerable.Range(0, 30).Select(i => Low(i % 5 * 60 + i / 10 * 13, i / 5 % 2 * 80, 50 + i / 10 * 220)).ToList()),
            ("signals", Enumerable.Range(0, 42).Select(i => i % 4 == 0 ? Signal(i % 7 * 70, i / 7 * 70) : Low(i % 7 * 70, i / 7 * 70)).ToList()),
            ("shut in", Enumerable.Range(0, 30).Select(i => Low(i % 6 * 70, i / 6 * 70) with { Sight = i % 2 == 0 ? shut : null }).ToList()),
        };
        foreach (var (name, lamps) in crowds)
        {
            var g = LampGrid.Build(lamps);
            var now = g.Seams();
            TestContext.Out.WriteLine($"{name}: cell {g.Cell} {g.Nx}x{g.Nz} overflow {g.Overflow} cycling {g.Cycling.Count}; now {now}");
            Assert.That(g.Overflow, Is.GreaterThan(0), $"{name}: the case needs cells that leave lamps out");
            Assert.That(now.Edges, Is.GreaterThan(20), name);
            Assert.That(now.Seams, Is.Zero, $"{name}: {now}");
            Assert.That(now.Worst, Is.LessThan(0.05f), $"{name}: the two sides agree to float rounding");
        }
        Assert.That(LampGrid.Build(crowds[3].Lamps).Cycling, Has.Count.GreaterThan(0));
    }

    /// <summary>The left-out light follows the floors: sixteen bright lamps on a tower's upper floor over a street with one
    /// dim lamp. The street lamp takes a slot in the cells it lights (each floor's brightest lamps rank first, though the
    /// cells' lamps a floor up are brighter at their own floor); every lattice point, at every layer (a block top), gives
    /// every lamp's exact light (to the rest's shared exponent), so the upper floor gives the street only what it gives it
    /// exactly, between the points too; and no edge steps.</summary>
    [Test]
    public void RestFollowsTheFloors()
    {
        static NightLamps.Lamp Up(double x, double y, double head, float emit) => new NightLamps.Lamp(
            new Vec3(x, y, head), 1000, Size: 8, Emit: new[] { emit, emit, emit * 0.6f }) with { Drop = 50 };
        var lamps = Enumerable.Range(0, 30).Select(i => Up(i % 6 * 25, i / 6 * 25, 650, 0.05f)).ToList();
        lamps.Add(Up(40, 40, 50, 0.004f));
        var g = LampGrid.Build(lamps);
        int street = g.Lamps.FindIndex(l => l.Head.Z == 50);
        Assert.That(street, Is.GreaterThanOrEqualTo(0));
        Assert.That(g.Overflow, Is.GreaterThan(0), "the cells leave lamps out");
        Assert.That(g.CellAt(40, -40), Does.Contain(street), "the street's brightest lamp takes a slot under the tower");
        Assert.That(g.CellAt(40, -40), Has.Count.EqualTo(LampGrid.Slots));
        Assert.That(g.Layers[0], Is.EqualTo(g.Y0));
        Assert.That(g.Rise, Is.EqualTo(LampGrid.Floor));
        for (int k = 0; k < g.Ny; k++) Assert.That(g.Layers[k], Is.EqualTo(g.Y0 + k * g.Rise));
        Assert.That(g.Y0 % LampGrid.Floor, Is.Zero, "the layers on the blocks' tops");
        const int q = LampGrid.RestNodes - 1;
        var up = new Vec3(0, 1, 0);
        int points = 0;
        for (int k = 0; k < g.Ny; k++)
        for (int gz = 0; gz < g.Wz; gz += 3)
        for (int gx = 0; gx < g.Wx; gx += 3)
        {
            var p = new Vec3(g.X0 + gx * (double)g.Cell / q, g.Layers[k], g.Z0 + gz * (double)g.Cell / q);
            double all = g.Lights.Sum(l => LampGrid.At(l, p, up).R);
            double shown = g.Shown(Math.Min(gx / q, g.Nx - 1), Math.Min(gz / q, g.Nz - 1), p, up).R;
            // RGB9E5 keeps nine bits under the shared exponent: half a step is at most 1/512 of the brightest channel
            Assert.That(shown, Is.EqualTo(all).Within(0.2).Percent.Or.EqualTo(all).Within(1e-9), $"point {gx},{gz} layer {k}");
            if (all > 0) points++;
        }
        Assert.That(points, Is.GreaterThan(1000));
        // on the street under the tower, between the points: within 2% of every lamp's light (the old rest gave the street
        // the upper lamps' light at their own floor, many times more)
        for (double x = -200; x <= 300; x += 7)
        for (double z = -300; z <= 200; z += 11)
        {
            var p = new Vec3(x, 0, z);
            double all = g.Lights.Sum(l => LampGrid.At(l, p, up).R);
            int cx = (int)Math.Floor((x - g.X0) / g.Cell), cz = (int)Math.Floor((z - g.Z0) / g.Cell);
            Assert.That(g.Shown(cx, cz, p, up).R, Is.EqualTo(all).Within(2).Percent, $"street {x},{z}");
        }
        var seams = g.Seams();
        Assert.That(seams.Seams, Is.Zero, seams.ToString());
    }

    /// <summary>Walls take the left-out light: two blocks of twenty lamps of one colour across a street from each other, so
    /// every cell leaves lamps out on both sides. At every lattice point between the blocks and under them, a wall facing
    /// either block gets every lamp's exact light (to the rest's shared exponent and the shares' bytes): the block behind
    /// the wall takes nothing from the block in front. Between the points on a block top the wall's foot stays within a
    /// few percent; no edge steps.</summary>
    [Test]
    public void WallsTakeTheLeftOutLight()
    {
        static NightLamps.Lamp Up(double x, double y, double head, float emit) => new NightLamps.Lamp(
            new Vec3(x, y, head), 1000, Size: 8, Emit: new[] { emit, emit, emit * 0.6f }) with { Drop = 50 };
        // the field's y is the grid's -z: one block at z -200..-275, the other at z 200..275
        var lamps = Enumerable.Range(0, 20).Select(i => Up(i % 5 * 25, 200 + i / 5 * 25, 350, 0.02f + 0.002f * i))
            .Concat(Enumerable.Range(0, 20).Select(i => Up(i % 5 * 25 + 10, -200 - i / 5 * 25, 350, 0.01f + 0.003f * i))).ToList();
        var g = LampGrid.Build(lamps);
        Assert.That(g.Overflow, Is.GreaterThan(0), "the cells leave lamps out");
        Assert.That(g.Faces.Concat(g.Tilts), Has.All.Length.EqualTo(g.Packed.Length));
        float low = g.Lights.Min(l => (float)l.At.Y);
        const int q = LampGrid.RestNodes - 1;
        var walls = new[] { new Vec3(0, 0, -1), new Vec3(0, 0, 1), new Vec3(1, 0, 0), new Vec3(-1, 0, 0) };
        int points = 0;
        for (int k = 0; k < g.Ny && g.Layers[k] <= low; k++)
        for (int gz = 0; gz < g.Wz; gz++)
        for (int gx = 0; gx < g.Wx; gx += 2)
        {
            var p = new Vec3(g.X0 + gx * (double)g.Cell / q, g.Layers[k], g.Z0 + gz * (double)g.Cell / q);
            if (Math.Abs(p.Z) > 150) continue;
            int cx = Math.Min(gx / q, g.Nx - 1), cz = Math.Min(gz / q, g.Nz - 1);
            // the shares' bytes: each within half a 255th of the side light, at most every lamp's light on the four walls
            double sides = walls.Sum(n => g.Lights.Sum(l => LampGrid.At(l, p, n).R));
            foreach (var n in walls)
            {
                double all = g.Lights.Sum(l => LampGrid.At(l, p, n).R);
                Assert.That(g.Shown(cx, cz, p, n).R, Is.EqualTo(all).Within(0.003 * all + sides / 510 + 1e-9), $"wall {n} at {gx},{gz} layer {k}");
                if (all > 0) points++;
            }
        }
        Assert.That(points, Is.GreaterThan(2000));
        // between the points on x and z, at the foot of a wall facing a block (a layer: a block top): within 3% of every
        // lamp's light (up a wall, between layers, the light is the two layers' blend)
        var toward = new Vec3(0, 0, -1);
        double worst = 0; string at = "";
        for (double x = -150; x <= 250; x += 7)
        for (double z = -100; z <= 100; z += 11)
        {
            var p = new Vec3(x, 0, z);
            double all = g.Lights.Sum(l => LampGrid.At(l, p, toward).R);
            int cx = (int)Math.Floor((x - g.X0) / g.Cell), cz = (int)Math.Floor((z - g.Z0) / g.Cell);
            double off = Math.Abs(g.Shown(cx, cz, p, toward).R - all) / Math.Max(all, 1e-6);
            if (off > worst) (worst, at) = (off, $"{x},{z} all {all}");
        }
        Assert.That(worst, Is.LessThan(0.03), at);
        var seams = g.Seams();
        Assert.That(seams.Seams, Is.Zero, seams.ToString());
    }

    /// <summary>A slope over lamps the cells leave out takes their light by its normal along their way, not by their side
    /// part alone: over a tight cluster of lamps (more than a cell names), seen from well away (a narrow cone), a surface
    /// facing straight up, out or down takes every lamp's light within a display step on a dark surface, and one tilted
    /// 30 or 60 degrees from up toward any side never less than a display step under it. (Lamps spread wide around a point
    /// under a slope share a side face's angle, so the slope takes the face's mean: <see cref="LampGrid.Tilts"/>.)
    /// The limit: the up and down faces sum the lamps of every side, so a slope leaning away from lamps above it (or a
    /// ceiling slope from lamps below) still takes their up face's light by its normal's up part; it is held to the
    /// bound measured here (a lamp just over the slope's plane, seen 30 degrees off it).</summary>
    [Test]
    public void SlopesOverLeftOutLampsTakeTheirLight()
    {
        static NightLamps.Lamp Up(double x, double y, double head, float emit) => new NightLamps.Lamp(
            new Vec3(x, y, head), 1000, Size: 8, Emit: new[] { emit, emit, emit * 0.6f }) with { Drop = 50 };
        var lamps = Enumerable.Range(0, 28).Select(i => Up(i % 7 * 6, i / 7 * 6, 350, 0.02f + 0.002f * i)).ToList();
        var g = LampGrid.Build(lamps);
        Assert.That(g.Overflow, Is.GreaterThan(0), "the cells leave lamps out");
        double cx0 = g.Lights.Average(l => l.At.X), cy0 = g.Lights.Average(l => l.At.Y), cz0 = g.Lights.Average(l => l.At.Z);
        const int q = LampGrid.RestNodes - 1;
        var normals = new List<Vec3> { new(0, 1, 0), new(0, -1, 0), new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };
        foreach (double tilt in new[] { 30.0, 60.0, 120.0 })
        foreach (var (hx, hz) in new[] { (0.0, 1.0), (0.0, -1.0), (1.0, 0.0), (-1.0, 0.0), (0.7071, 0.7071), (-0.7071, 0.7071), (0.7071, -0.7071), (-0.7071, -0.7071) })
        {
            double t = tilt * Math.PI / 180;
            normals.Add(new Vec3(hx * Math.Sin(t), Math.Cos(t), hz * Math.Sin(t)));
        }
        int points = 0; double worstOver = 0, worstUnder = 0, worstTilted = 0, worstTiltedUp = 0;
        string overAt = "", underAt = "", tiltedAt = "", tiltedUpAt = "";
        double worstNegative = 0; string negativeAt = "";
        for (int k = 0; k < g.Ny; k++)
        for (int gz = 0; gz < g.Wz; gz++)
        for (int gx = 0; gx < g.Wx; gx++)
        {
            double y = g.Layers[k], x = g.X0 + (double)gx / q * g.Cell, z = g.Z0 + (double)gz / q * g.Cell;
            double away = Math.Sqrt((x - cx0) * (x - cx0) + (y - cy0) * (y - cy0) + (z - cz0) * (z - cz0));
            if (away < 250) continue;
            int cx = Math.Min(gx / q, g.Nx - 1), cz = Math.Min(gz / q, g.Nz - 1);
            var p = new Vec3(x, y, z);
            for (int ni = 0; ni < normals.Count; ni++)
            {
                var n = normals[ni];
                double all = g.Lights.Sum(l => LampGrid.At(l, p, n).R), shown = g.Shown(cx, cz, p, n).R;
                var rest = g.RestFacing(p, n);
                double low = Math.Min(rest.R, Math.Min(rest.G, rest.B));
                if (low < worstNegative) (worstNegative, negativeAt) = (low, $"{x},{y},{z} n {n} rest {rest}");
                if (all <= 0 && shown <= 0) continue;
                points++;
                double over = LampGrid.Steps((float)shown, (float)all), under = LampGrid.Steps((float)all, (float)shown);
                if (ni >= 6 && n.Y > 0 && over > worstTiltedUp) (worstTiltedUp, tiltedUpAt) = (over, $"{x},{y},{z} n {n} shown {shown} all {all}");
                if (ni >= 6) { if (over > worstTilted) (worstTilted, tiltedAt) = (over, $"{x},{y},{z} n {n} shown {shown} all {all}"); }
                else if (over > worstOver) (worstOver, overAt) = (over, $"{x},{y},{z} n {n} shown {shown} all {all}");
                if (under > worstUnder) (worstUnder, underAt) = (under, $"{x},{y},{z} n {n} shown {shown} all {all}");
            }
        }
        TestContext.Out.WriteLine($"points {points} over {worstOver:0.00} at {overAt} | under {worstUnder:0.00} at {underAt} | tilted {worstTilted:0.00} at {tiltedAt} | tilted up {worstTiltedUp:0.00} at {tiltedUpAt}");
        Assert.That(points, Is.GreaterThan(1000));
        // the up face's loss never takes more than the up face gives: the left-out light is never under none
        Assert.That(worstNegative, Is.GreaterThanOrEqualTo(0), negativeAt);
        Assert.That(worstOver, Is.LessThan(1), overAt);
        // a surface tilted up loses from the up face the side faces it turns from (LampGrid.RestFacing): 35.0 steps at
        // worst, 50.5 without
        Assert.That(worstTiltedUp, Is.LessThan(37), tiltedUpAt);
        // (the tilted faces between the side and up faces: 44.9 steps at worst here, a face tilted down; 106 with twelve
        // slots a cell)
        Assert.That(worstTilted, Is.LessThan(46), tiltedAt);
        Assert.That(worstUnder, Is.LessThan(1), underAt);
    }

    /// <summary>The rest carries no light over a left-out lamp's head: a tight cluster of lamps (more than a cell names)
    /// with their heads between two floors, and a roof over them; a roof facing up, at any height over the heads, takes no
    /// light from them (a plain blend between the layers carried the light under the heads up to the next floor), nor a
    /// floor facing down under them. The ends lie at the heads (LampGrid.Ends).</summary>
    [Test]
    public void NoRestLightOverALampsHead()
    {
        static NightLamps.Lamp Up(double x, double y, double head, float emit) => new NightLamps.Lamp(
            new Vec3(x, y, head), 1000, Size: 8, Emit: new[] { emit, emit, emit * 0.6f }) with { Drop = 50 };
        var lamps = Enumerable.Range(0, 30).Select(i => Up(i % 6 * 6, i / 6 * 6, 337, 0.02f + 0.002f * i)).ToList();
        var g = LampGrid.Build(lamps);
        Assert.That(g.Overflow, Is.GreaterThan(0), "the cells leave lamps out");
        int below = (int)Math.Floor(g.LayerOf(337));
        Assert.That(g.Layers[below], Is.LessThan(337f));
        Assert.That(g.Layers[below + 1], Is.GreaterThan(337f), "the heads between two layers");
        Assert.That(g.Ends.Count(e => e != 0xFFFF), Is.GreaterThan(0));
        Assert.That(g.Ends.Where(e => e != 0xFFFF).Max(e => e & 255) / 255.0 * g.Rise + g.Layers[below], Is.LessThanOrEqualTo(337));
        var up = new Vec3(0, 1, 0);
        var down = new Vec3(0, -1, 0);
        int points = 0, under = 0;
        for (double y = 338; y < 700; y += 9)
        for (double x = -400; x <= 400; x += 13)
        for (double z = -400; z <= 400; z += 17)
        {
            int cx = (int)Math.Floor((x - g.X0) / g.Cell), cz = (int)Math.Floor((z - g.Z0) / g.Cell);
            if (cx < 0 || cz < 0 || cx >= g.Nx || cz >= g.Nz) continue;
            Assert.That(g.Shown(cx, cz, new Vec3(x, y, z), up).R, Is.Zero, $"roof {x},{y},{z}");
            points++;
            double yu = 674 - y;
            Assert.That(g.Shown(cx, cz, new Vec3(x, yu, z), down).R, Is.Zero, $"floor under {x},{yu},{z}");
            under++;
        }
        Assert.That(points, Is.GreaterThan(1000));
        Assert.That(under, Is.GreaterThan(1000));
    }

    /// <summary>Every lamp's light ends at its range: the exact light (and the shader's, which reads the range as the same
    /// 32-bit float from the table) is exactly 0 from the range out, and its window takes it there smoothly (no step at the
    /// range). The rest's lattice holds the exact light at its points, so a left-out lamp's light runs on past its range at
    /// most one lattice step (a quarter cell across, a layer gap up), under a display step there, and is exactly 0 past
    /// that.</summary>
    [Test]
    public void TheLightEndsAtTheRange()
    {
        static NightLamps.Lamp Up(double x, double y, double head, float emit) => new NightLamps.Lamp(
            new Vec3(x, y, head), 1000, Size: 8, Emit: new[] { emit, emit, emit * 0.6f }) with { Drop = 50 };
        var lamps = Enumerable.Range(0, 30).Select(i => Up(i % 6 * 6, i / 6 * 6, 350, 0.02f + 0.002f * i)).ToList();
        var g = LampGrid.Build(lamps);
        Assert.That(g.Overflow, Is.GreaterThan(0), "the cells leave lamps out");
        var dirs = new[] { new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, -1), new Vec3(0.6, -0.48, 0.64) };
        foreach (var l in g.Lights)
        foreach (var u in dirs)
        {
            var n = new Vec3(-u.X, -u.Y, -u.Z);
            Vec3 At(double d) => new(l.At.X + u.X * d, l.At.Y + u.Y * d, l.At.Z + u.Z * d);
            // exactly at the range the window leaves float rounding (1e-17 of the light), past it nothing
            Assert.That(LampGrid.At(l, At(l.Range), n).R, Is.LessThan(1e-12f));
            Assert.That(LampGrid.At(l, At(l.Range * (1 + 1e-6)), n).R, Is.Zero);
            Assert.That(LampGrid.At(l, At(l.Range + 0.01), n).R, Is.Zero);
            Assert.That(LampGrid.At(l, At(l.Range * 0.995), n).R, Is.GreaterThan(0f));
            Assert.That(LampGrid.Steps(LampGrid.At(l, At(l.Range * 0.995), n).R, 0), Is.LessThan(0.01), "the window ends smoothly");
        }
        string lights = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldLights.cs"));
        Assert.That(lights, Does.Contain("table[a + 3] = l.Range;"));
        string inc = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "ms2_lamps.gdshaderinc"));
        Assert.That(inc, Does.Contain("float d2 = dot(to, to), r2 = a.w * a.w;"));
        Assert.That(inc, Does.Contain("if (d2 >= r2) { return vec3(0.0); }"));
        double across = Math.Sqrt(2) * g.Cell / (LampGrid.RestNodes - 1), past = Math.Sqrt(across * across + g.Rise * g.Rise);
        int band = 0, outside = 0; double worst = 0;
        var up = new Vec3(0, 1, 0);
        var normals = new[] { up, new Vec3(0, -1, 0), new Vec3(1, 0, 0), new Vec3(0, 0, -1) };
        for (double y = g.Y0; y <= g.Layers[^1]; y += 23)
        for (double x = g.X0; x < g.X0 + g.Nx * g.Cell; x += 37)
        for (double z = g.Z0; z < g.Z0 + g.Nz * g.Cell; z += 41)
        {
            var p = new Vec3(x, y, z);
            double gap = g.Lights.Min(l => Math.Sqrt((l.At.X - x) * (l.At.X - x) + (l.At.Y - y) * (l.At.Y - y) + (l.At.Z - z) * (l.At.Z - z)) - l.Range);
            if (gap < 0) continue;
            int cx = Math.Min((int)((x - g.X0) / g.Cell), g.Nx - 1), cz = Math.Min((int)((z - g.Z0) / g.Cell), g.Nz - 1);
            foreach (var n in normals)
            {
                float shown = g.Shown(cx, cz, p, n).R;
                if (gap > past) { Assert.That(shown, Is.Zero, $"past {x},{y},{z}"); outside++; }
                else { worst = Math.Max(worst, LampGrid.Steps(shown, 0)); band++; }
            }
        }
        TestContext.Out.WriteLine($"range: band {band} worst {worst:0.000} steps, outside {outside}");
        Assert.That(band, Is.GreaterThan(100));
        Assert.That(outside, Is.GreaterThan(1000));
        Assert.That(worst, Is.LessThan(1));
    }

    /// <summary>RGB9E5 as the GPU reads it: a 9-bit mantissa a channel under the largest's exponent, rounded to nearest.</summary>
    [Test]
    public void RestPacksAsTheGpuReadsIt()
    {
        Assert.That(LampGrid.PackRgb9e5(0, 0, 0), Is.Zero);
        Assert.That(LampGrid.UnpackRgb9e5(LampGrid.PackRgb9e5(1, 0.5f, 0.25f)), Is.EqualTo((1f, 0.5f, 0.25f)));
        // 1.0 is mantissa 256 under exponent 16 (2^(16 - 24) * 256 = 1)
        Assert.That(LampGrid.PackRgb9e5(1, 0, 0), Is.EqualTo(256u | 16u << 27));
        var rnd = new Random(7);
        for (int i = 0; i < 2000; i++)
        {
            float r = (float)Math.Pow(10, rnd.NextDouble() * 6 - 4), g = r * (float)rnd.NextDouble(), b = r * (float)rnd.NextDouble();
            var (ur, ug, ub) = LampGrid.UnpackRgb9e5(LampGrid.PackRgb9e5(r, g, b));
            float most = MathF.Max(r, MathF.Max(g, b)) / 511f;
            Assert.That(Math.Abs(ur - r), Is.LessThanOrEqualTo(most), $"{r}");
            Assert.That(Math.Abs(ug - g), Is.LessThanOrEqualTo(most), $"{g}");
            Assert.That(Math.Abs(ub - b), Is.LessThanOrEqualTo(most), $"{b}");
        }
    }

    /// <summary>A slot's share (<see cref="LampGrid.Share"/>): 1 over the whole cell when it lights every edge and corner
    /// exactly, else 1 inside the outer quarter of the cell and falling to 0 at an edge or corner whose bit is clear, the
    /// same either side of an edge for two cells' masks that agree there; and the shader reads the grid's six texels a
    /// cell.</summary>
    [Test]
    public void ShareFadesToTheEdgesTheNextCellLeavesTheLampOut()
    {
        Assert.That(LampGrid.Share(255, 0, 0), Is.EqualTo(1f));
        Assert.That(LampGrid.Share(255, 0.5, 1), Is.EqualTo(1f));
        // every bit but the west edge and the corners on it
        byte m = 255 & ~(1 | 16 | 64);
        Assert.That(LampGrid.Share(m, 0, 0.5), Is.Zero);
        Assert.That(LampGrid.Share(m, 0.125, 0.5), Is.EqualTo(0.5f).Within(1e-6));
        Assert.That(LampGrid.Share(m, 0.25, 0.5), Is.EqualTo(1f));
        Assert.That(LampGrid.Share(m, 1, 0.5), Is.EqualTo(1f));
        Assert.That(LampGrid.Share(m, 1, 0), Is.EqualTo(1f));
        Assert.That(LampGrid.Share(m, 0.125, 0), Is.EqualTo(0.5f).Within(1e-6), "the north edge's corner on the west is clear");
        // the west edge of one cell is the east edge of the next: the same share along it
        byte east = 255 & ~(2 | 32 | 128);
        for (double t = 0; t <= 1; t += 0.0625)
            Assert.That(LampGrid.Share(m, 0, t), Is.EqualTo(LampGrid.Share(east, 1, t)), $"t {t}");
        var g = LampGrid.Build(Enumerable.Range(0, 30).Select(i => Lamp(i % 6 * 60, i / 6 * 60) with { Drop = 300 }).ToList());
        var texels = g.Texels();
        Assert.That(texels, Has.Length.EqualTo(g.Nx * g.Nz * LampGrid.Slots * 2));
        int c = g.Nx * (g.Nz / 2) + g.Nx / 2;
        const int n = LampGrid.Slots;
        Assert.That(texels.Skip(c * n * 2).Take(n), Is.EqualTo(g.Cells.Skip(c * n).Take(n)));
        Assert.That(texels.Skip(c * n * 2 + n).Take(n), Is.EqualTo(g.Masks.Skip(c * n).Take(n)));
        Assert.That(g.Masks.Skip(c * n).Take(n), Has.Some.Not.EqualTo((byte)255), "the middle cell fades a lamp");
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

    /// <summary>A cell ranks a cycling lamp by the lenses it may show, each shut in as its own sight from there, not by its
    /// head with every way open: twelve brighter lamps over the cell whose lenses their own models shut in all round never
    /// take the slots from the lamp that lights it, which would leave that lamp to the left-out light's lattice, whose up
    /// face lights a slope facing away from it.</summary>
    [Test]
    public void ALensItsModelShutsInTakesNoSlot()
    {
        static AlphaAnim Blink() => new() { KeyType = 1, Times = new[] { 0f, 1f, 1.001f, 2f, 2.001f, 4f },
            Values = new[] { 1f, 1f, 0f, 0f, 1f, 1f }, Start = 0, Stop = 4, Frequency = 1 };
        float[] shut = { 0f, 0f, 0f, 0f }, white = { 1f, 1f, 1f };
        var lamps = new List<NightLamps.Lamp> { Lamp(0) };
        for (int k = 0; k < LampGrid.Slots; k++)
        {
            double a = k * 2 * Math.PI / LampGrid.Slots;
            var head = new Vec3(30 * Math.Cos(a), 30 * Math.Sin(a), 300);
            var cycle = NightLamps.GlowCycle.Of(new NightLamps.GlowCycle.Part[] { new(white, 1f, Blink(), 1f, head, 10f, shut) }, false);
            lamps.Add(Lamp(head.X, head.Y, 1f) with { Cycle = cycle });
        }
        var g = LampGrid.Build(lamps);
        Assert.That(g.Lights, Has.Count.EqualTo(LampGrid.Slots + 1));
        Assert.That(g.Cycling, Has.Count.EqualTo(LampGrid.Slots));
        // a slope 200 units off the lamp's foot, facing away from it (+x and up): the lamp gives it nothing
        var n = new Vec3(1 / Math.Sqrt(1.25), 0.5 / Math.Sqrt(1.25), 0);
        foreach (double x in new[] { 0.0, 120, 200, 260 })
        {
            var p = new Vec3(x, 0, 0);
            int cx = (int)Math.Floor((p.X - g.X0) / g.Cell), cz = (int)Math.Floor((p.Z - g.Z0) / g.Cell);
            float exact = LampGrid.At(g.Lights[0], p, n).R, shown = g.Shown(cx, cz, p, n).R;
            Assert.That(LampGrid.Steps(shown, exact), Is.LessThan(1f), $"x {x}: shown {shown} exact {exact}");
            Assert.That(g.CellAt(x, 0), Does.Contain(0), $"x {x}: the cell names the lamp that lights it");
        }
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

    [Test]
    public void ALampStraightOverTakesTheWholeSide()
    {
        // a tilt byte of 255 decodes to 1: tan(pi/2) in floats is -2.29e7, which would light the point, not take none
        Assert.That(LampGrid.SideShare(0.5f, 0.5f, 1f), Is.EqualTo(0f));
        Assert.That(LampGrid.SideShare(0.5f, 0.5f, 254f / 255), Is.EqualTo(0f));
        Assert.That(LampGrid.SideShare(0.5f, 0f, 1f), Is.EqualTo(0.5f));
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
            "return clamp(v.x - dot(v.yzw, to) / d, 0.0, 1.0) * clamp(f.x - dot(f.yzw, to) / d, 0.0, 1.0);",
            "float seen = ms2_lamp_seen(v, f, to, d);",
            "return b.rgb * (seen * w * w * ndl / max(d2, b.w * b.w));",
            $"ivec2 t = ivec2(c.x * {LampGrid.Slots / 2}, c.y);",
            "vec2 f = (g - vec2(c)) * 4.0;",
            $"for (int k = 0; k < {LampGrid.Slots}; k++) {{",
            $"if (k > 0 && (k & 3) == 0) {{ ids = texelFetch(ms2_lamp_grid, t + ivec2(k >> 2, 0), 0) * 255.0; masks = texelFetch(ms2_lamp_grid, t + ivec2({LampGrid.Slots / 4} + (k >> 2), 0), 0) * 255.0; }}",
            $"vec4 masks = texelFetch(ms2_lamp_grid, t + ivec2({LampGrid.Slots / 4}, 0), 0) * 255.0;",
            $"for (int k = 0; k < {LampGrid.Slots / 4}; k++) {{ vec4 ids = texelFetch(ms2_lamp_grid, t + ivec2(k, 0), 0) * 255.0;",
            $"float m = texelFetch(ms2_lamp_grid, t + ivec2({LampGrid.Slots / 4} + k, 0), 0)[j] * 255.0;",
            "int id = int(ids[k & 3] + 0.5) - 1;",
            "texelFetch(ms2_lamp_table, ivec2(id, 2), 0), texelFetch(ms2_lamp_table, ivec2(id, 3), 0), p, n);",
            "if (id < 0) { break; }",
            // LampGrid.Share: the slot's share on the cell's five by five points, its mask's bits on the edges and corners
            "float s = ms2_lamp_share(uint(masks[k & 3] + 0.5), f);",
            "if (s > 0.0) { sum += s * ms2_lamp_at(",
            "if (m == 255u) { return 1.0; }",
            "ivec2 i = min(ivec2(f), ivec2(3));",
            "return mix(mix(ms2_lamp_node(m, i.x, i.y), ms2_lamp_node(m, i.x + 1, i.y), u.x), mix(ms2_lamp_node(m, i.x, i.y + 1), ms2_lamp_node(m, i.x + 1, i.y + 1), u.x), u.y);",
            "if (k == 0) { bit = j == 0 ? 4 : (j == 4 ? 6 : 0); }",
            "else if (k == 4) { bit = j == 0 ? 5 : (j == 4 ? 7 : 1); }",
            "else if (j == 0) { bit = 2; }",
            "else if (j == 4) { bit = 3; }",
            "return float(((m | 256u) >> uint(bit)) & 1u);",
            // LampGrid.RestFacing: the lattice's texels, RestNodes - 1 a cell on x and z and a layer a floor, filtered between
            // them; the up or down face by its ends (LampGrid.Lattice); the faces the normal points to by its x, y and z
            "global uniform sampler3D ms2_lamp_rest : filter_linear;",
            "global uniform sampler3D ms2_lamp_pos_x : filter_linear;",
            "global uniform sampler3D ms2_lamp_neg_x : filter_linear;",
            "global uniform sampler3D ms2_lamp_pos_z : filter_linear;",
            "global uniform sampler3D ms2_lamp_neg_z : filter_linear;",
            "global uniform sampler3D ms2_lamp_down : filter_linear;",
            "global uniform sampler3D ms2_lamp_tilt_under : filter_linear;",
            "global uniform sampler3D ms2_lamp_tilt_over : filter_linear;",
            "return max(side - y * min(tan(min(tilt, 0.996) * 1.5707964), 64.0), 0.0);",
            "vec3 lsize = vec3(textureSize(ms2_lamp_rest, 0));",
            $"vec3 rest_at = vec3(g * {LampGrid.RestNodes - 1}.0, (p.y - ms2_lamp_rise.x) * ms2_lamp_rise.y);",
            "vec3 uvw = (rest_at + 0.5) / lsize;",
            "global uniform sampler3D ms2_lamp_ends : filter_linear;",
            "float layer = clamp(floor(rest_at.z), 0.0, max(lsize.z - 2.0, 0.0));",
            "float u = clamp(rest_at.z - layer, 0.0, 1.0);",
            "vec2 ends = max(textureLod(ms2_lamp_ends, vec3(uvw.xy, (layer + 0.5) / lsize.z), 0.0).rg, vec2(1.0 / 255.0));",
            "float uy = n.y >= 0.0 ? min(u / ends.r, 1.0) : 1.0 - min((1.0 - u) / ends.g, 1.0);",
            "vec3 uvw_y = vec3(uvw.xy, (layer + uy + 0.5) / lsize.z);",
            "vec3 face_y = n.y >= 0.0 ? textureLod(ms2_lamp_rest, uvw_y, 0.0).rgb : textureLod(ms2_lamp_down, uvw_y, 0.0).rgb;",
            "vec3 face_x = n.x >= 0.0 ? textureLod(ms2_lamp_pos_x, uvw, 0.0).rgb : textureLod(ms2_lamp_neg_x, uvw, 0.0).rgb;",
            "vec3 face_z = n.z >= 0.0 ? textureLod(ms2_lamp_pos_z, uvw, 0.0).rgb : textureLod(ms2_lamp_neg_z, uvw, 0.0).rgb;",
            "vec4 tilt = n.y >= 0.0 ? textureLod(ms2_lamp_tilt_under, uvw, 0.0) : textureLod(ms2_lamp_tilt_over, uvw, 0.0);",
            "float wx = ms2_lamp_side(abs(n.x), abs(n.y), n.x >= 0.0 ? tilt.r : tilt.g);",
            "float wz = ms2_lamp_side(abs(n.z), abs(n.y), n.z >= 0.0 ? tilt.b : tilt.a);",
            "vec3 lit_y = abs(n.y) * face_y;",
            "if (n.y >= 0.0) {",
            "vec3 away_x = n.x >= 0.0 ? textureLod(ms2_lamp_neg_x, uvw, 0.0).rgb : textureLod(ms2_lamp_pos_x, uvw, 0.0).rgb;",
            "vec3 away_z = n.z >= 0.0 ? textureLod(ms2_lamp_neg_z, uvw, 0.0).rgb : textureLod(ms2_lamp_pos_z, uvw, 0.0).rgb;",
            "vec4 over = textureLod(ms2_lamp_tilt_over, uvw, 0.0);",
            "float kx = abs(n.x) - ms2_lamp_side(abs(n.x), n.y, n.x >= 0.0 ? over.g : over.r);",
            "float kz = abs(n.z) - ms2_lamp_side(abs(n.z), n.y, n.z >= 0.0 ? over.a : over.b);",
            "lit_y = max(lit_y - kx * away_x - kz * away_z, vec3(0.0));",
            "const float MS2_LAMP_GAIN = 2.5;",
            "return (sum + lit_y + wx * face_x + wz * face_z) * (ms2_lamp_dim * MS2_LAMP_GAIN);",
        })
            Assert.That(inc, Does.Contain(FieldLightShaderMirrorTests.Flat(line)));
        string project = FieldLightShaderMirrorTests.GameFile("project.godot");
        foreach (var (type, g) in new[] { ("sampler2D", "ms2_lamp_table"), ("sampler2D", "ms2_lamp_grid"), ("sampler3D", "ms2_lamp_rest"), ("sampler3D", "ms2_lamp_pos_x"), ("sampler3D", "ms2_lamp_neg_x"), ("sampler3D", "ms2_lamp_pos_z"), ("sampler3D", "ms2_lamp_neg_z"), ("sampler3D", "ms2_lamp_down"), ("sampler3D", "ms2_lamp_tilt_under"), ("sampler3D", "ms2_lamp_tilt_over"), ("sampler3D", "ms2_lamp_ends"), ("vec3", "ms2_lamp_cells"), ("vec2", "ms2_lamp_rise"), ("float", "ms2_lamp_dim") })
        {
            Assert.That(inc, Does.Contain($"global uniform {type} {g}"), g);
            Assert.That(project, Does.Contain($"\n{g}={{"), $"{g} in project.godot");
        }
        // the grid's image: twelve texels a cell, twenty-four id bytes then twenty-four mask bytes; the table four rows; the
        // share's lattice is the rest's (f runs 0..4 across a cell)
        Assert.That(LampGrid.Slots, Is.EqualTo(24));
        Assert.That(inc, Does.Contain(FieldLightShaderMirrorTests.Flat($"c.x * {LampGrid.Slots / 2} >= size.x")));
        Assert.That(LampGrid.RestNodes, Is.EqualTo(5));
        // no lamp light depends on the view: no view vector, no specular, anywhere in the lamps' code
        foreach (var word in new[] { "VIEW", "SPECULAR", "CAMERA", "EYE" })
            Assert.That(inc, Does.Not.Contain(word), word);
        string lights = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldLights.cs"));
        Assert.That(lights, Does.Contain("Image.CreateFromData(grid.Nx * LampGrid.Slots / 2, grid.Nz, false, Image.Format.Rgba8, grid.Texels())"));
        Assert.That(lights, Does.Contain("Image.CreateFromData(n, 4, false, Image.Format.Rgbaf, bytes)"));
        Assert.That(lights, Does.Contain("Image.CreateFromData(grid.Wx, grid.Wz, false, format, texels)"));
        Assert.That(lights, Does.Contain("lattice.Create(format, grid.Wx, grid.Wz, grid.Ny, false, slices);"));
        Assert.That(lights, Does.Contain("Lattice(grid, grid.Packed, Image.Format.Rgbe9995)"));
        Assert.That(lights, Does.Contain("Lattice(grid, grid.Faces[k - 1], Image.Format.Rgbe9995)"));
        Assert.That(lights, Does.Contain("Lattice(grid, grid.Tilts[k - 6], Image.Format.Rgba8)"));
        Assert.That(lights, Does.Contain("lampTiltNames = { \"ms2_lamp_tilt_under\", \"ms2_lamp_tilt_over\" }"));
        Assert.That(lights, Does.Contain("lampFaceNames = { \"ms2_lamp_pos_x\", \"ms2_lamp_neg_x\", \"ms2_lamp_pos_z\", \"ms2_lamp_neg_z\", \"ms2_lamp_down\" }"));
        Assert.That(lights, Does.Contain("new Vector2(grid.Y0, 1f / grid.Rise)"));
        Assert.That(lights, Does.Contain("Lattice(grid, grid.Ends, Image.Format.Rg8)"));
        string field = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("shaders", "field_lit.gdshader"));
        Assert.That(field, Does.Contain("#include \"res://shaders/ms2_lamps.gdshaderinc\""));
        Assert.That(field, Does.Contain("vec3 lamp = ms2_lamps(world_pos, normalize(world_normal));"));
        // the lamp shadow takes the lamps' gain with the night share, so a shadow takes off all the light the grid gave
        Assert.That(field, Does.Contain("lamp_alb = lamp_a * (ms2_lamp_dim * MS2_LAMP_GAIN);"));
        // the lamp shadow takes its shadow off the share of the lamp's exact light the pixel's cell takes, and writes no specular
        Assert.That(field, Does.Contain("float taken = id >= 0 ? ms2_lamp_taken(world_pos, id) : 0.0;"));
        Assert.That(field, Does.Contain("* (lc.b / rg) * taken);"));
        Assert.That(field, Does.Not.Contain("SPECULAR_LIGHT"));
    }

    /// <summary>The lattice waits for the lamps: the field's grid is built without it (the cells, masks and lights the field's
    /// draws need at load), and BuildLattice later gives the very arrays a full build does; DropLattice empties them once the
    /// GPU holds them, and the left-out light on the CPU is then 0.</summary>
    [Test]
    public void TheLatticeIsBuiltLaterTheSame()
    {
        var lamps = Enumerable.Range(0, 30).Select(i => Lamp(i * 50)).ToList();
        var full = LampGrid.Build(lamps);
        var later = LampGrid.Build(lamps, lattice: false);
        Assert.That(full.Packed, Is.Not.Empty);
        Assert.That(later.Packed, Is.Empty);
        Assert.That(later.Ends, Is.Empty);
        Assert.That(later.Cells, Is.EqualTo(full.Cells));
        Assert.That(later.Masks, Is.EqualTo(full.Masks));
        later.BuildLattice();
        Assert.That((later.Wx, later.Wz, later.Ny, later.Y0, later.Rise), Is.EqualTo((full.Wx, full.Wz, full.Ny, full.Y0, full.Rise)));
        Assert.That(later.Packed, Is.EqualTo(full.Packed));
        for (int a = 0; a < full.Faces.Length; a++) Assert.That(later.Faces[a], Is.EqualTo(full.Faces[a]), $"face {a}");
        for (int a = 0; a < full.Tilts.Length; a++) Assert.That(later.Tilts[a], Is.EqualTo(full.Tilts[a]), $"tilt {a}");
        Assert.That(later.Ends, Is.EqualTo(full.Ends));
        Assert.That(later.RestAt(250, 0, 0), Is.EqualTo(full.RestAt(250, 0, 0)));
        later.DropLattice();
        Assert.That(later.Packed, Is.Empty);
        Assert.That(later.Faces.All(f => f.Length == 0) && later.Tilts.All(t => t.Length == 0) && later.Ends.Length == 0);
        Assert.That(later.RestFacing(new Vec3(250, 0, 0), new Vec3(0, 1, 0)), Is.EqualTo((0f, 0f, 0f)));
    }

    /// <summary>The field's grid comes without its lattice, which a worker bakes from the first night share over 0 (a day visit
    /// bakes none) and the field's frames upload a texture each, every global set with the last, its CPU arrays then dropped; the next grid set (another field's,
    /// or none: a dungeon) first points every lamp global at a stand-in, then frees the last grid's textures.</summary>
    [Test]
    public void TheLatticeWaitsForTheDuskAndTheTexturesGo()
    {
        string lights = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "FieldLights.cs"));
        foreach (var line in new[]
        {
            "LampGrid.Build(NightLamps.Free(set, lamps ?? Array.Empty<NightLamps.Lamp>()), frozenAt, lattice: false);",
            "public static void SetLamps(LampGrid grid) { FreeLamps();",
            "LatticeStandIns(); latticeFor = grid; } PublishLampDim(); }",
            "if (d > 0f && latticeFor != null) BeginLattice();",
            "grid.BuildLattice();",
            "if (built != grid || built != lampsShown || built.Packed.Length == 0) return;",
            "grid.DropLattice();",
            // a texture a frame; the globals only with the last (no frame mixes baked and stand-in textures)
            "int k = latticeStep++;",
            "if (k == lattice.Length - 1) { RenderingServer.GlobalShaderParameterSet(lampRestName, lattice[0]);",
            "if (k < lattice.Length - 1) return; latticeUp = null;",
            "latticeBake = null; latticeUp = null;",
            // the stand-ins before the frees
            "LatticeStandIns(); if (noTable == null)",
            "RenderingServer.GlobalShaderParameterSet(lampGridName, noGrid); for (int a = 0; a < lattice.Length; a++) { lattice[a]?.Dispose(); lattice[a] = null; }",
            "lampGridTexture?.Dispose();",
            "lampTableTexture?.Dispose();",
            "SetLamps(null);",
        })
            Assert.That(lights, Does.Contain(FieldLightShaderMirrorTests.Flat(line)), line);
        // one bake place
        Assert.That(lights.IndexOf("Task.Run(", StringComparison.Ordinal), Is.EqualTo(lights.LastIndexOf("Task.Run(", StringComparison.Ordinal)));
        string field = FieldLightShaderMirrorTests.Flat(FieldLightShaderMirrorTests.GameFile("scripts", "Field.cs"));
        Assert.That(field, Does.Contain("FieldLights.PollLattice(lampGrid);"));
    }
}
