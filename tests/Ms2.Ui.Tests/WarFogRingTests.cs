using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The sight range's war fog (CWarFogEffect, warfogeffect.cpp): its ring (BuildMesh :136-192), its rebuild test (NeedsRebuild
/// :119-132) and its per-update move and refit (FUN_141b73530 :78-117). Before it a field with the sight range drew no fog.
/// </summary>
[TestFixture, DataFixture]
public class WarFogRingTests
{
    static bool NoRay(Vector3 o, Vector3 d, float l, out Vector3 hit) { hit = default; return false; }

    [Test]
    public void TheRingIsClearInsideAndDarkFromTheEdgeOut()
    {
        var r = new WarFogRing();
        Assert.That((r.Radius, r.Flag24, r.Alpha, r.Fitted, r.Z, r.Tick, r.Built), Is.EqualTo((-1f, true, 0.45f, false, 0f, 0u, false)));
        r.Build(450, true, 0.3f, false, 7000);
        Assert.That(r.Tick, Is.EqualTo(7000u), "the build ends with m_nTick = now (:191)");
        Assert.That(r.Positions[0], Is.EqualTo(new Vector3(400, 0, 0)));
        Assert.That(r.Positions[1], Is.EqualTo(new Vector3(500, 0, 0)));
        Assert.That(r.Positions[2], Is.EqualTo(new Vector3(2450, 0, 0)));
        Assert.That((r.Alphas[0], r.Alphas[1], r.Alphas[2]), Is.EqualTo((0f, 0.3f, 0.3f)));
        // column 63 is at 2 pi, on column 0: the ring is closed
        Assert.That(Vector3.Distance(r.Positions[63 * 3 + 2], r.Positions[2]), Is.LessThan(0.01f));
        for (int i = 0; i < WarFogRing.Columns; i++)
        {
            Assert.That(r.Positions[i * 3].Length(), Is.EqualTo(400f).Within(0.01f));
            Assert.That(r.Positions[i * 3 + 1].Length(), Is.EqualTo(500f).Within(0.01f));
            Assert.That(r.Positions[i * 3 + 2].Length(), Is.EqualTo(2450f).Within(0.05f));
        }
    }

    [Test]
    public void TheTrianglesAreTheClientsQuadsCounterClockwiseFromAbove()
    {
        var t = WarFogRing.Triangles;
        Assert.That(t.Length, Is.EqualTo(252 * 3));
        // SetQuad(0, 0, 1, 4, 3) and SetQuad(2, 1, 2, 5, 4): (a, b, d), (b, c, d)
        Assert.That(t.Take(12).Select(x => (int)x), Is.EqualTo(new[] { 0, 1, 3, 1, 4, 3, 1, 2, 4, 2, 5, 4 }));
        Assert.That(t.Max(), Is.EqualTo((ushort)191));
        var r = new WarFogRing();
        r.Build(450, true, 0.45f, false, 0);
        for (int i = 0; i < t.Length; i += 3)
        {
            var a = r.Positions[t[i]]; var b = r.Positions[t[i + 1]]; var c = r.Positions[t[i + 2]];
            Assert.That(Vector3.Cross(b - a, c - a).Z, Is.GreaterThan(0f), $"triangle {i / 3}");
        }
    }

    [Test]
    public void ItIsRebuiltOnlyWhenThePropertyChanges()
    {
        var r = new WarFogRing();
        Assert.That(r.NeedsRebuild(450, true, 0.45f, false), Is.True);   // no mesh yet
        r.Build(450, true, 0.45f, false, 0);
        Assert.That(r.NeedsRebuild(450, true, 0.45f, false), Is.False);
        Assert.That(r.NeedsRebuild(450, true, 0.4505f, false), Is.False);   // within 0.001
        Assert.That(r.NeedsRebuild(451, true, 0.45f, false), Is.True);
        Assert.That(r.NeedsRebuild(450, false, 0.45f, false), Is.True);
        Assert.That(r.NeedsRebuild(450, true, 0.46f, false), Is.True);
        Assert.That(r.NeedsRebuild(450, true, 0.45f, true), Is.True);
    }

    [Test]
    public void TheCenterRidesAboveTheViewerAndEasesItsHeight()
    {
        var r = new WarFogRing();
        int rays = 0;
        WarFogRing.RayCast count = (Vector3 o, Vector3 d, float l, out Vector3 h) => { rays++; h = default; return false; };
        Assert.That(r.Update(450, true, 0.45f, false, new Vector3(10, 20, 100), 5000, count), Is.EqualTo(2));
        Assert.That(r.Center, Is.EqualTo(new Vector3(10, 20, 87.5f)));   // (100 + 75 + 0) / 2
        Assert.That(r.Update(450, true, 0.45f, false, new Vector3(10, 20, 100), 6000, count), Is.EqualTo(0));
        Assert.That(r.Center.Z, Is.EqualTo(131.25f));                      // (175 + 87.5) / 2
        Assert.That((rays, r.Tick), Is.EqualTo((0, 5000u)), "a round ring is never refit (the tick is the build's)");
    }

    [Test]
    public void AFittedRingStopsAtTheWallsAndRefitsTenMsAfterItsBuild()
    {
        var r = new WarFogRing();
        var calls = new List<(Vector3 O, Vector3 D, float L)>();
        // a wall 300 along +x from the center
        WarFogRing.RayCast wall = (Vector3 o, Vector3 d, float l, out Vector3 h) =>
        {
            calls.Add((o, d, l));
            if (d.X > 0.99f) { h = o + d * 300f; return true; }
            h = default; return false;
        };
        Assert.That(r.Update(450, true, 0.45f, true, new Vector3(0, 0, -75), 5000, wall), Is.EqualTo(2));
        Assert.That((calls.Count, r.Tick), Is.EqualTo((0, 5000u)), "the build sets m_nTick (:191): no refit in its update");
        Assert.That(r.Positions[0], Is.EqualTo(new Vector3(400, 0, 0)), "built round");
        Assert.That(r.Update(450, true, 0.45f, true, new Vector3(0, 0, -75), 5010, wall), Is.EqualTo(0));
        Assert.That(calls, Is.Empty, "5010 is not past m_nTick 5000 + 10");
        Assert.That(r.Update(450, true, 0.45f, true, new Vector3(0, 0, -75), 5011, wall), Is.EqualTo(1));
        Assert.That(calls.Count, Is.EqualTo(64));
        Assert.That(calls.All(c => c.L == 400f && c.O == r.Center), Is.True);
        Assert.That(r.Positions[0], Is.EqualTo(new Vector3(350, 0, 0)));   // the hit + 50, inner and outer alike
        Assert.That(r.Positions[1], Is.EqualTo(new Vector3(350, 0, 0)));
        Assert.That(r.Positions[2], Is.EqualTo(new Vector3(2450, 0, 0)), "the far column is never refit");
        Assert.That(Vector3.Distance(r.Positions[63 * 3], r.Positions[0]), Is.LessThan(0.01f));   // 2 pi lands on the wall too
        Assert.That(r.Positions[32 * 3].Length(), Is.EqualTo(400f).Within(0.01f));
        Assert.That(r.Positions[32 * 3 + 1].Length(), Is.EqualTo(500f).Within(0.01f));
        Assert.That(r.Tick, Is.EqualTo(5011u));
        calls.Clear();
        Assert.That(r.Update(450, true, 0.45f, true, new Vector3(0, 0, -75), 5021, wall), Is.EqualTo(0));
        Assert.That(calls, Is.Empty, "5021 is not past 5011 + 10");
        r.Update(450, true, 0.45f, true, new Vector3(0, 0, -75), 5022, wall);
        Assert.That(calls.Count, Is.EqualTo(64));
    }

    [Test]
    public void AnUpdateAllocatesNothing()
    {
        var r = new WarFogRing();
        WarFogRing.RayCast ray = NoRay;
        uint now = 100;
        int builds = 0, refits = 0;
        void Round(int i)
        {
            // a fitted build, its refit 20 ms on, then a round build: each path once per round
            int a = r.Update(450, true, 0.45f, true, new Vector3(i, 0, 0), now += 20, ray);
            int b = r.Update(450, true, 0.45f, true, new Vector3(i, 0, 0), now += 20, ray);
            int c = r.Update(450, true, 0.45f, false, new Vector3(i, 0, 0), now += 20, ray);
            builds += (a == 2 ? 1 : 0) + (c == 2 ? 1 : 0);
            refits += b == 1 ? 1 : 0;
        }
        for (int i = 0; i < 100; i++) Round(i);
        builds = refits = 0;
        // 5 parts of 200 rounds, the least kept: a single window over the 1000 rounds also counted the compile of this loop
        // (on-stack replacement), which read bytes once in a loaded 2-core Release run and 0 in 8 runs after
        long bytes = Alloc.LeastOfParts(5, k => { for (int i = 100 + 200 * k; i < 300 + 200 * k; i++) Round(i); });
        Assert.That(bytes, Is.Zero);
        Assert.That((builds, refits), Is.EqualTo((2000, 1000)), "every round builds twice and refits once");
    }

    static readonly Regex Sight = new(@"<action\s+name=""(?<n>[^""]*Sight[^""]*)""(?<a>[^>]*)>", RegexOptions.IgnoreCase);
    static readonly Regex Attr = new(@"(?<k>\w+)=""(?<v>[^""]*)""");

    /// <summary>
    /// Every sight range a field trigger sets (the trigger action sight_range: enable, range, rangeZ, border): the Maple2
    /// server sends the border as the alpha percent (Opacity) with Opaque false, so each one draws a round ring that keeps
    /// its alpha in 0..1 and its clear middle open.
    /// </summary>
    [Test, GameData]
    public void EveryTriggerSightRangeBuildsARing()
    {
        var packs = new PackSet(DataSets.Dir());
        var seen = new SortedDictionary<string, int>();
        int files = 0, actions = 0;
        foreach (var n in packs.List("Xml").Where(n => n.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml")))
        {
            var text = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n));
            if (text.IndexOf("Sight", StringComparison.OrdinalIgnoreCase) < 0) continue;
            bool any = false;
            foreach (Match m in Sight.Matches(text))
            {
                var at = Attr.Matches(m.Groups["a"].Value).ToDictionary(x => x.Groups["k"].Value, x => x.Groups["v"].Value, StringComparer.OrdinalIgnoreCase);
                string key = $"{m.Groups["n"].Value} " + string.Join(" ", at.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"));
                seen[key] = seen.GetValueOrDefault(key) + 1;
                actions++;
                any = true;
                byte border = at.TryGetValue("border", out var b) && byte.TryParse(b, out var bv) ? bv : (byte)0;
                var r = new WarFogRing();
                Assert.That(r.Update(450, true, border * 0.01f, false, Vector3.Zero, 1000, NoRay), Is.EqualTo(2), key);
                Assert.That(r.Alphas.All(a => a >= 0f && a <= 1f), Is.True, key);
                Assert.That(r.Positions[0].Length(), Is.LessThan(r.Positions[1].Length()), key);
            }
            if (any) files++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {actions} sight actions in {files} trigger files");
        foreach (var kv in seen) TestContext.Progress.WriteLine($"  {kv.Value} x {kv.Key}");
        Assert.That(actions, Is.GreaterThan(0));
    }
}
