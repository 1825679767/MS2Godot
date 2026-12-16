using System.Numerics;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The npc playout (<see cref="NpcPlayout{T}"/>, <see cref="PlayoutClock"/>, <see cref="SmoothOffset"/>) against the client's own
/// drawing of sync blocks (CNpc::ApplySyncBlock places a block's point when it is read, unit_14108e1e0_npcactorandvibrate.cpp:883;
/// CNpc::vfunc_53 @0x1410952f0 moves the npc on by the block's velocity, :2350), on simulated block streams (<see cref="PlayoutSim"/>)
/// and on the retail sniffs' npc blocks.
/// </summary>
[DataFixture]
public class NpcPlayoutTests
{
    [Test]
    public void OnlyABlockThatMovesAStandingOrWalkingNpcWaits()
    {
        static bool E(byte block, short seq = 0, byte npc = 1, bool dead = false, bool pushed = false, bool arc = false, bool eases = false, int ride = 0) =>
            NpcBlockPlayout.Eligible(block, seq, npc, dead, pushed, arc, eases, ride);
        Assert.That(E(1) && E(2) && E(0, npc: 0) && E(0, npc: 1) && E(0, npc: 2), "idle and walk blocks, and keep blocks of a standing or walking npc");
        // a block that keeps the npc's state while it is hit, casting, stunned or talking is that state's, not a walk
        foreach (byte npc in new byte[] { 0xd, 0x10, 0x12, 0x16 }) Assert.That(E(0, npc: npc), Is.False, $"keep block in state 0x{npc:x}");
        Assert.That(E(0, seq: -2) || E(1, seq: -3), Is.False, "a jump arc (NpcJumpArc)");
        Assert.That(E(0xd) || E(6) || E(0x10), Is.False, "a hit, a jump, a skill");
        Assert.That(E(1, dead: true) || E(1, pushed: true) || E(1, arc: true) || E(1, eases: true), Is.False, "dead, pushed, in an arc, easing");
        Assert.That(E(1, ride: 7), Is.False, "riding another actor");
    }

    static readonly SimNet Steady = new(0.0, 0.0, 0.0);
    static readonly SimNet SteadyFar = new(0.3, 0.0, 0.0);
    static readonly SimNet Jitter20 = new(0.3, 0.02, 0.0);
    static readonly SimNet Jitter50 = new(0.3, 0.05, 0.02);
    static readonly SimNet Jitter50Near = new(0.0, 0.05, 0.02);
    static readonly SimNet Jitter100 = new(0.3, 0.1, 0.02);

    static List<SimBlock> walkers, boss;
    static List<SimBlock> WalkersStream => walkers ??= PlayoutSim.Walkers(10, 60, 7);
    /// <summary>A boss's blocks: fast, and every 0.2 s (the fork's battle cadence).</summary>
    static List<SimBlock> BossStream => boss ??= PlayoutSim.Walkers(2, 60, 9, 250, 400, 0.2, 0.2);

    static IEnumerable<TestCaseData> Streams()
    {
        yield return new TestCaseData("walkers").SetArgDisplayNames("walkers");
        yield return new TestCaseData("boss").SetArgDisplayNames("boss");
    }

    static List<SimBlock> Stream(string name) => name == "boss" ? BossStream : WalkersStream;

    [TestCaseSource(nameof(Streams))]
    public void ASteadyConnectionDrawsExactlyAsTheClient(string name)
    {
        foreach (var net in new[] { Steady, SteadyFar })
        {
            var c = PlayoutSim.Run(Stream(name), net, PlayoutSim.Mode.Client);
            var p = PlayoutSim.Run(Stream(name), net, PlayoutSim.Mode.Playout);
            Assert.That(p.MeanDelay, Is.EqualTo(0), $"{net}: no lateness, no delay");
            Assert.That(p.MeanErr, Is.EqualTo(c.MeanErr).Within(1e-6), $"{net}: mean error");
            Assert.That(p.ErrMax, Is.EqualTo(c.ErrMax).Within(1e-4), $"{net}: largest error");
            Assert.That(p.Pops, Is.EqualTo(c.Pops), $"{net}: pops");
        }
    }

    [TestCaseSource(nameof(Streams))]
    public void AJitteryConnectionNoLongerPops(string name)
    {
        foreach (var net in new[] { Jitter50, Jitter100 })
        {
            var c = PlayoutSim.Run(Stream(name), net, PlayoutSim.Mode.Client);
            var p = PlayoutSim.Run(Stream(name), net, PlayoutSim.Mode.Playout);
            TestContext.Out.WriteLine($"{name} {net}\n  client  {c}\n  playout {p}");
            Assert.That(c.PopsPerMin, Is.GreaterThan(20), $"{net}: the client draws the jitter as jumps");
            Assert.That(p.PopsPerMin, Is.LessThan(1), $"{net}: pops per npc-minute");
            Assert.That(p.ErrMax, Is.LessThan(c.ErrMax), $"{net}: largest error");
            Assert.That(p.MeanErr, Is.LessThan(c.MeanErr), $"{net}: mean error");
            Assert.That(p.Back * 10, Is.LessThan(c.Back), $"{net}: frames drawn against the walk");
        }
    }

    [Test]
    public void TheDelayFollowsTheJitterNotTheLatency()
    {
        double D(SimNet net) => PlayoutSim.Run(WalkersStream, net, PlayoutSim.Mode.Playout).MeanDelay;
        double d20 = D(Jitter20), d50 = D(Jitter50), d50near = D(Jitter50Near), d100 = D(Jitter100);
        TestContext.Out.WriteLine($"delay ±20 {d20 * 1000:F0} ms, ±50 {d50 * 1000:F0} ms (no latency {d50near * 1000:F0} ms), ±100 {d100 * 1000:F0} ms");
        Assert.That(d20, Is.LessThan(0.04), "±20 ms: a small buffer");
        Assert.That(d50, Is.InRange(0.04, 0.12), "±50 ms");
        Assert.That(d100, Is.GreaterThan(d50).And.LessThanOrEqualTo(PlayoutClock.Max), "±100 ms");
        Assert.That(d50near, Is.EqualTo(d50).Within(0.005), "300 ms of latency alone adds nothing");
    }

    [Test]
    public void TheClockIsZeroUnderTheFloorAndMovesAtItsRates()
    {
        var c = new PlayoutClock();
        for (int k = 0; k < 7; k++) c.Sample(0.1);
        Assert.That(c.Target, Is.EqualTo(0), "under 8 samples");
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(0.01);
        c.Tick(1);
        Assert.That(c.Delay, Is.EqualTo(0), "lateness under the floor: blocks play as read");
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(0.1);
        Assert.That(c.Target, Is.EqualTo(0.1 + PlayoutClock.Margin).Within(1e-9));
        c.Tick(0.1);
        Assert.That(c.Delay, Is.EqualTo(PlayoutClock.RiseRate * 0.1).Within(1e-9), "rises at its rate");
        c.Tick(1);
        Assert.That(c.Delay, Is.EqualTo(c.Target).Within(1e-9));
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(0);
        c.Tick(1);
        Assert.That(c.Delay, Is.EqualTo(0.105 - PlayoutClock.FallRate).Within(1e-9), "falls slowly");
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(0.9);
        c.Tick(10);
        Assert.That(c.Delay, Is.EqualTo(PlayoutClock.Max), "capped");
        c.Reset();
        Assert.That(c.Delay, Is.EqualTo(0));
        Assert.That(c.Target, Is.EqualTo(0));
    }

    static PlayoutClock Delayed(double lateness)
    {
        var c = new PlayoutClock();
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(lateness);
        c.Tick(10);
        return c;
    }

    [Test]
    public void WithoutADelayABlockPlaysAsItIsRead()
    {
        var played = new List<(string, float)>();
        var q = new NpcPlayout<string>((s, late) => played.Add((s, late)));
        q.Push(1, "a", Vector3.Zero, new Vector3(200, 0, 0), true, 5.0);
        Assert.That(played, Is.EqualTo(new[] { ("a", 0f) }));
        Assert.That(q.Count, Is.EqualTo(0));
    }

    [Test]
    public void AnotherEventPlaysTheNpcsWaitingBlocksFirstAndInOrder()
    {
        var played = new List<string>();
        var q = new NpcPlayout<string>((s, _) => played.Add(s), Delayed(0.1));
        q.Push(1, "a1", Vector3.Zero, new Vector3(200, 0, 0), true, 10.0);
        q.Push(2, "b1", new Vector3(500, 0, 0), new Vector3(200, 0, 0), true, 10.0);
        q.Push(1, "a2", new Vector3(10, 0, 0), new Vector3(200, 0, 0), true, 10.05);
        Assert.That(played, Is.Empty, "both wait for the delay");
        q.Push(1, "a3 (a skill)", new Vector3(20, 0, 0), Vector3.Zero, false, 10.06);
        Assert.That(played, Is.EqualTo(new[] { "a1", "a2", "a3 (a skill)" }));
        Assert.That(q.Count, Is.EqualTo(1), "the other npc's block still waits");
        q.Flush(2);
        Assert.That(played[^1], Is.EqualTo("b1"));
    }

    [Test]
    public void AHeldBlockPlaysWhenDueAndIsDrawnOnByAtMostMaxAhead()
    {
        var played = new List<(string S, float Late)>();
        var clock = Delayed(0.1);
        var q = new NpcPlayout<string>((s, late) => played.Add((s, late)), clock);
        q.Push(1, "a", Vector3.Zero, new Vector3(200, 0, 0), true, 10.0);
        double due = 10.0 - clock.Typical + clock.Delay;
        q.Update(due - 0.01, 1.0 / 60);
        Assert.That(played, Is.Empty);
        q.Update(due + 0.02, 1.0 / 60);
        Assert.That(played.Count, Is.EqualTo(1));
        Assert.That(played[0].Late, Is.EqualTo(0.02f).Within(1e-4));
        Assert.That(q.Held, Is.EqualTo(1));
        q.Push(1, "b", new Vector3(100, 0, 0), new Vector3(200, 0, 0), true, 10.4);
        q.Update(13, 1.0 / 60);
        Assert.That(played[^1], Is.EqualTo(("b", NpcPlayout<string>.MaxAhead)));
    }

    [Test]
    public void ABlockOnTheWalkLineIsStampedFromTheMotion()
    {
        var played = new List<string>();
        var clock = Delayed(0.1);
        var q = new NpcPlayout<string>((s, _) => played.Add(s), clock);
        long before = clock.Samples;
        q.Push(1, "a", Vector3.Zero, new Vector3(200, 0, 0), true, 10.0);
        Assert.That(clock.Samples, Is.EqualTo(before), "a first block has no line: no sample");
        q.Update(10.0, 0);
        // 60 units on at 200/s: sent 0.3 s after the first, read 0.35 s after: 0.05 s late
        q.Push(1, "b", new Vector3(60, 2, 0), new Vector3(200, 0, 0), true, 10.35);
        Assert.That(clock.Samples, Is.EqualTo(before + 1));
        // off the line (a turn): stamped as typically late, no sample
        q.Push(1, "c", new Vector3(60, 200, 0), new Vector3(0, 200, 0), true, 10.5);
        Assert.That(clock.Samples, Is.EqualTo(before + 1));
    }

    [Test]
    public void ForgetAndResetDropTheWaitingBlocks()
    {
        var played = new List<string>();
        var q = new NpcPlayout<string>((s, _) => played.Add(s), Delayed(0.1));
        q.Push(1, "a", Vector3.Zero, new Vector3(200, 0, 0), true, 10.0);
        q.Push(2, "b", Vector3.Zero, new Vector3(200, 0, 0), true, 10.0);
        q.Forget(1);
        Assert.That(q.Count, Is.EqualTo(1));
        q.Reset();
        Assert.That(q.Count, Is.EqualTo(0));
        Assert.That(q.Clock.Delay, Is.EqualTo(0));
        q.Update(20, 1.0 / 60);
        Assert.That(played, Is.Empty);
    }

    [Test]
    public void ASmallStepIsDrawnAwayAndALargeOneSnaps()
    {
        var o = new SmoothOffset();
        Assert.That(o.Place(new Vector3(40, 0, 0), Vector3.Zero), Is.True);
        Assert.That(o.Offset, Is.EqualTo(new Vector3(40, 0, 0)));
        o.Step(SmoothOffset.Tau);
        Assert.That(o.Offset.X, Is.EqualTo(40 / MathF.E).Within(1e-3));
        for (int k = 0; k < 120; k++) o.Step(1f / 60);
        Assert.That(o.Offset, Is.EqualTo(Vector3.Zero), "gone within two seconds");
        Assert.That(o.Place(new Vector3(SmoothOffset.Max, 0, 0), Vector3.Zero), Is.False, "a warp, a pull: snaps");
        Assert.That(o.Offset, Is.EqualTo(Vector3.Zero));
    }

    /// <summary>The npc blocks of the retail sniffs, per sniff (the first <paramref name="seconds"/> of each), sent at the time
    /// they were recorded (so the capture's own jitter is in the stream).</summary>
    static IEnumerable<List<SimBlock>> SniffStreams(RetailNpcSniffs sniffs, int maxFiles, double seconds)
    {
        int n = 0;
        foreach (var f in sniffs.Files())
        {
            var t = sniffs.Tracker();
            var list = new List<SimBlock>();
            long t0 = -1;
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient) continue;
                if (t0 < 0) t0 = p.Ticks;
                double at = (p.Ticks - t0) / 1e7;
                if (at > seconds) break;
                if (!sniffs.Feed(t, p)) continue;
                while (t.Events.TryDequeue(out var e))
                    if (e is NpcMovedEvent m)
                        list.Add(new SimBlock(m.Sync.ObjectId, at, m.Sync.Position.ToVector3(), m.Sync.Velocity.ToVector3(), m.Sync.State is 0 or 1 or 2));
            }
            if (list.Count < 50) continue;
            yield return list;
            if (++n >= maxFiles) yield break;
        }
    }

    /// <summary>The retail capture's own arrival jitter: the client drew it as jumps, the playout does not.</summary>
    [Test, GameData]
    public void TheRetailSniffsPopLess()
    {
        using var sniffs = new RetailNpcSniffs();
        var c = new SimResult();
        var p = new SimResult();
        int files = 0;
        foreach (var blocks in SniffStreams(sniffs, 8, 60))
        {
            files++;
            c.Add(PlayoutSim.Run(blocks, Steady, PlayoutSim.Mode.Client));
            p.Add(PlayoutSim.Run(blocks, Steady, PlayoutSim.Mode.Playout));
        }
        TestContext.Out.WriteLine($"{sniffs.Set} {files} sniffs\n  client  {c}\n  playout {p}");
        Assert.That(files, Is.GreaterThan(0));
        Assert.That(c.PopsPerMin, Is.GreaterThan(2), "the capture's jitter shows in the client");
        Assert.That(p.PopsPerMin * 4, Is.LessThan(c.PopsPerMin), "pops per npc-minute");
    }

    static readonly (string Name, SimNet Net)[] Nets =
    {
        ("0 ms", Steady),
        ("0 ms +-50 2%", Jitter50Near),
        ("150 ms +-50 2%", new SimNet(0.15, 0.05, 0.02)),
        ("300 ms +-50 2%", Jitter50),
        ("300 ms +-100 2%", Jitter100),
        ("300 ms +-20", Jitter20),
    };

    /// <summary>The number tables of the report (PLAYOUT_OUT names the file; .synthetic and .kms2/.gms2 are added). Slow: the
    /// sniff table runs 60 sniffs of 180 s at every net.</summary>
    [Test, GameData, Explicit("writes the report's number tables; slow")]
    public void Tables()
    {
        string outPath = Environment.GetEnvironmentVariable("PLAYOUT_OUT");
        if (string.IsNullOrEmpty(outPath)) Assert.Ignore("PLAYOUT_OUT needed");
        using (var w = new StreamWriter(outPath + ".synthetic"))
            foreach (var (label, blocks) in new[] { ("walkers", PlayoutSim.Walkers(20, 120, 7)), ("boss", PlayoutSim.Walkers(3, 120, 9, 250, 400, 0.2, 0.2)) })
                foreach (var (name, net) in Nets)
                {
                    w.WriteLine($"{label,-8} {name,-16} client  {PlayoutSim.Run(blocks, net, PlayoutSim.Mode.Client)}");
                    w.WriteLine($"{label,-8} {name,-16} playout {PlayoutSim.Run(blocks, net, PlayoutSim.Mode.Playout)}");
                }
        using var sniffs = new RetailNpcSniffs();
        using var s = new StreamWriter(outPath + "." + sniffs.Set);
        var sums = Nets.Select(_ => (C: new SimResult(), P: new SimResult(), D: 0.0)).ToArray();
        int files = 0;
        foreach (var blocks in SniffStreams(sniffs, 60, 180))
        {
            files++;
            for (int k = 0; k < Nets.Length; k++)
            {
                var p = PlayoutSim.Run(blocks, Nets[k].Net, PlayoutSim.Mode.Playout);
                sums[k].C.Add(PlayoutSim.Run(blocks, Nets[k].Net, PlayoutSim.Mode.Client));
                sums[k].P.Add(p);
                sums[k].D += p.MeanDelay;
            }
        }
        s.WriteLine($"{sniffs.Set}: {files} sniffs");
        for (int k = 0; k < Nets.Length; k++)
        {
            sums[k].P.MeanDelay = sums[k].D / Math.Max(1, files);
            s.WriteLine($"{Nets[k].Name,-16} client  {sums[k].C}");
            s.WriteLine($"{Nets[k].Name,-16} playout {sums[k].P}");
        }
    }
    /// <summary>
    /// <paramref name="npcs"/> npcs walking at 100 units a second, a block every 0.3 s each, one in three read 80 ms late,
    /// pushed into <paramref name="q"/> over <paramref name="frames"/> 60 Hz frames from frame <paramref name="from"/>.
    /// </summary>
    static void Walk(NpcPlayout<int> q, int npcs, int from, int frames, int[] sent)
    {
        const float dt = 1f / 60;
        for (int f = from; f < from + frames; f++)
        {
            double now = f * dt;
            for (int k = 0; k < npcs; k++)
            {
                int j = sent[k];
                double at = j * 0.3 + k * 0.006;
                if (now < at + (j % 3 == 0 ? 0.08 : 0)) continue;
                q.Push(k, j, new Vector3(100f * (float)(j * 0.3), 50f * k, 0), new Vector3(100, 0, 0), true, now);
                sent[k] = j + 1;
            }
            q.Update(now, dt);
        }
    }

    [Test]
    public void TheNpcPlayoutAllocatesNothingPerFrame()
    {
        // 50 npcs walking on a jittery connection: blocks wait, play late and drawn ahead; no allocation once warm
        const int Npcs = 50, Frames = 600;
        long played = 0;
        var q = new NpcPlayout<int>((_, _) => played++);
        var sent = new int[Npcs];
        Walk(q, Npcs, 0, Frames, sent);
        Assume.That(q.Clock.Delay, Is.GreaterThan(0), "the delay runs");
        int from = Frames;
        long bytes = Ms2Godot.Tests.Alloc.Least(() => { Walk(q, Npcs, from, Frames, sent); from += Frames; });
        Assert.That(q.Held, Is.GreaterThan(1000), "blocks waited");
        Assert.That(bytes, Is.LessThan(256));
    }

    /// <summary>The least time of 7 <see cref="NpcPlayout{T}.Update"/> calls with <paramref name="n"/> npcs' blocks due
    /// behind <paramref name="n"/> npcs' blocks not due yet.</summary>
    static double UpdateTime(int n)
    {
        double least = double.MaxValue;
        for (int rep = 0; rep < 7; rep++)
        {
            var q = new NpcPlayout<int>((_, _) => { }, Delayed(0.1));
            // read at 0.2 and 0 a typical 0.1 s late, played after the 0.105 s delay: due at 0.205 and 0.005
            for (int k = 0; k < n; k++) q.Push(k, k, Vector3.Zero, Vector3.Zero, true, 0.2);
            for (int k = n; k < 2 * n; k++) q.Push(k, k, Vector3.Zero, Vector3.Zero, true, 0.0);
            Assume.That(q.Count, Is.EqualTo(2 * n));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            q.Update(0.1, 0);
            sw.Stop();
            Assume.That(q.Count, Is.EqualTo(n));
            least = Math.Min(least, sw.Elapsed.TotalMilliseconds);
        }
        return least;
    }

    [Test]
    public void AFrameOfTheNpcPlayoutCostsInProportionToItsBlocks()
    {
        // the blocks of every npc wait in one list: a frame scans it once, not once per waiting block
        UpdateTime(500);
        double small = UpdateTime(2000), large = UpdateTime(8000);
        TestContext.Progress.WriteLine($"2000 + 2000 blocks {small:0.000} ms, 8000 + 8000 {large:0.000} ms, ratio {large / small:0.0}");
        Assert.That(large / small, Is.LessThan(8), "4 times the blocks: linear is about 4, quadratic 16");
    }
}
