using System.Numerics;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// Other players at a high and uneven ping: the client's record queue (CStateManager FUN_1417db2e0 / FUN_1417dc230 /
/// FUN_1417dbd00, statemanager.cpp:355-560) against the same queue fed through the playout (<see cref="RemotePcStates.Playout"/>),
/// on <see cref="PcPlayoutSim"/>'s senders: a run record every 0.1 s one per packet (GMS2's cadence) and a record every
/// 0.02 s sent in batches every 0.1 s (KMS's).
/// </summary>
public class PcPlayoutTests
{
    static readonly SimNet Steady = new(0, 0, 0), SteadyFar = new(0.3, 0, 0);
    static readonly SimNet[] Jittery = { new(0.15, 0.05, 0.02), new(0.3, 0.05, 0.02), new(0.3, 0.1, 0.02) };

    static (SimResult Client, SimResult Playout, int ClientSnaps, int PlayoutSnaps, int Smoothed) Both(double cadence, double batch, SimNet net)
    {
        var c = PcPlayoutSim.Run(8, 60, 5, cadence, batch, net, false, out int cs, out _);
        var p = PcPlayoutSim.Run(8, 60, 5, cadence, batch, net, true, out int ps, out int sm);
        TestContext.Progress.WriteLine($"cadence {cadence * 1000:0} ms batch {batch * 1000:0} ms, {net.Latency * 1000:0} ms +-{net.Jitter * 1000:0} {net.Bunch:P0}");
        TestContext.Progress.WriteLine($"  client  {c} snaps {cs}");
        TestContext.Progress.WriteLine($"  playout {p} snaps {ps} smoothed {sm}");
        return (c, p, cs, ps, sm);
    }

    [Test]
    public void ASteadyConnectionDrawsExactlyAsTheClient()
    {
        foreach (var net in new[] { Steady, SteadyFar })
        {
            var (c, p, cs, ps, sm) = Both(0.1, 0, net);
            Assert.That(p.MeanDelay, Is.EqualTo(0), $"{net}: no lateness, no delay");
            Assert.That(p.MeanErr, Is.EqualTo(c.MeanErr).Within(1e-6), $"{net}: mean error");
            Assert.That(p.ErrMax, Is.EqualTo(c.ErrMax).Within(1e-4), $"{net}: largest error");
            Assert.That(p.Pops, Is.EqualTo(c.Pops), $"{net}: pops");
            Assert.That((ps, sm), Is.EqualTo((cs, 0)), $"{net}: snaps, nothing smoothed");
        }
    }

    static IEnumerable<TestCaseData> Senders()
    {
        yield return new TestCaseData(0.1, 0.0).SetArgDisplayNames("a record a packet");
        yield return new TestCaseData(0.02, 0.1).SetArgDisplayNames("records in batches");
    }

    [TestCaseSource(nameof(Senders))]
    public void AJitteryConnectionNoLongerRunsPastTheSender(double cadence, double batch)
    {
        foreach (var net in Jittery)
        {
            var (c, p, cs, ps, _) = Both(cadence, batch, net);
            Assert.That(c.Overshoot, Is.GreaterThan(1000), $"{net}: the client runs on past a stop while its queue is dry");
            Assert.That(p.Overshoot * 10, Is.LessThan(c.Overshoot), $"{net}: frames off a standing sender");
            Assert.That(p.MeanErr * 3, Is.LessThan(c.MeanErr), $"{net}: mean error");
            Assert.That(p.ErrMax, Is.LessThan(c.ErrMax), $"{net}: largest error");
            Assert.That(p.PopsPerMin, Is.LessThan(0.5), $"{net}: pops per PC-minute");
            Assert.That(ps, Is.LessThanOrEqualTo(cs).And.EqualTo(0), $"{net}: snaps");
            Assert.That(p.MeanDelay, Is.LessThanOrEqualTo(PlayoutClock.Max), $"{net}: delay");
        }
    }

    [Test]
    public void TheSendersOwnBatchingIsPlayedAtItsPace()
    {
        var (c, p, cs, ps, _) = Both(0.02, 0.1, Steady);
        Assert.That(p.MeanErr * 3, Is.LessThan(c.MeanErr), "mean error");
        Assert.That(p.ErrMax, Is.LessThan(c.ErrMax), "largest error");
        Assert.That(p.MeanDelay, Is.LessThan(0.12), "a buffer of about one batch");
        Assert.That(ps, Is.LessThanOrEqualTo(cs));
    }

    // ---- the playout itself ------------------------------------------------------------------------------------------

    static readonly Vector3 P = new(100, 200, 0);

    static (RemotePcStatesTests.Body Body, RemotePcStates States) Standing(PlayoutClock clock)
    {
        var body = new RemotePcStatesTests.Body { Position = P };
        var st = new RemotePcStates(body) { Playout = clock };
        st.Spawn();
        for (int f = 0; f < 6; f++) st.Update(1f / 60);
        st.SequenceEnded(RemotePcStates.ActJumpLand);
        st.Update(1f / 60);
        return (body, st);
    }

    static PlayoutClock Delayed(double lateness)
    {
        var c = new PlayoutClock();
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(lateness);
        c.Tick(10);
        return c;
    }

    static SyncRecord Run(Vector3 at) => RemotePcStatesTests.Rec(2, 0x18, at, new Vector2(0, 1), 0.1f);

    [Test]
    public void WithoutADelayARecordGoesToTheQueueAsItIsRead()
    {
        var (_, st) = Standing(new PlayoutClock());
        st.Receive(Run(P));
        Assert.That((st.HeldCount, st.Queued), Is.EqualTo((0, 1)));
    }

    [Test]
    public void WithADelayRecordsWaitAndGoToTheQueueInOrderAtTheirPace()
    {
        var (_, st) = Standing(Delayed(0.1));
        st.Receive(Run(P));
        st.Receive(Run(P + new Vector3(25, 25, 0)));
        Assert.That((st.HeldCount, st.Queued), Is.EqualTo((2, 0)), "both wait for the delay");
        st.Update(1f / 60);
        Assert.That(st.HeldCount, Is.EqualTo(1), "the first is due a typical lateness before it was read");
        for (int f = 0; f < 5; f++) st.Update(1f / 60);
        Assert.That(st.HeldCount, Is.EqualTo(1), "the second follows the first by its time (0.1 s)");
        st.Update(1f / 60);
        Assert.That(st.HeldCount, Is.EqualTo(0));
    }

    [Test]
    public void AnotherPacketAboutThePcPushesItsHeldRecordsFirst()
    {
        var (_, st) = Standing(Delayed(0.1));
        // 0.05 s records: the queue keeps the newest 100 ms (FUN_1417db2e0), so both stay in it
        st.Receive(RemotePcStatesTests.Rec(2, 0x18, P, new Vector2(0, 1), 0.05f));
        st.Receive(RemotePcStatesTests.Rec(2, 0x18, P + new Vector3(12, 12, 0), new Vector2(0, 1), 0.05f));
        Assert.That(st.HeldCount, Is.EqualTo(2));
        st.ServerState(0, 100, 100);
        Assert.That(st.HeldCount, Is.EqualTo(0));
        Assert.That(st.Queued, Is.EqualTo(2));
    }

    /// <summary>Records read on time, one every <paramref name="gap"/> s for 30 s; the clock's delay after.</summary>
    static double DelayAfter(int state, float time, double gap)
    {
        var clock = new PlayoutClock();
        var (_, st) = Standing(clock);
        const float dt = 1f / 60;
        double next = 0;
        var at = P;
        for (int f = 0; f < 30 * 60; f++)
        {
            clock.Tick(dt);
            if (f * dt >= next)
            {
                st.Receive(RemotePcStatesTests.Rec(state, state == 27 ? 0x84 : 0x18, at, new Vector2(0, 1), time));
                at += new Vector3(0, 30, 0); next += gap;
            }
            st.Update(dt);
        }
        TestContext.Progress.WriteLine($"state {state} record {time * 1000:0} ms every {gap * 1000:0} ms: delay {clock.Delay * 1000:0} ms");
        return clock.Delay;
    }

    [Test]
    public void ASwimmerOnASteadyConnectionGetsNoDelay()
    {
        // Swim makes a record on a sub change or once a second (stateswim.cpp:273-288): a 100 ms record and then a gap,
        // read on time; the gap is not lateness
        Assert.That(DelayAfter(27, 0.1f, 0.35), Is.EqualTo(0), "swim records a third of a second apart");
        Assert.That(DelayAfter(27, 0.1f, 0.45), Is.EqualTo(0), "swim records almost half a second apart");
        // a run record every 0.1 s read on time: chained, no lateness either
        Assert.That(DelayAfter(2, 0.1f, 0.1), Is.EqualTo(0), "run records one after the other");
    }

    /// <summary>
    /// A sender walking for 30 s at <paramref name="frame"/> s a frame: a record a frame (statewalk.cpp:393), its time
    /// written in whole ms cut down (statesyncobject.cpp:127, packet.h:112), sent <paramref name="perPacket"/> records to a
    /// packet and read on time; the clock's delay after.
    /// </summary>
    static double DelayAfterWalk(double frame, int perPacket)
    {
        var clock = new PlayoutClock();
        var (_, st) = Standing(clock);
        const float dt = 1f / 60;
        float written = (short)((float)frame * 1000f) / 1000f;
        int sent = 0;
        var at = P;
        for (int f = 0; f < 30 * 60; f++)
        {
            clock.Tick(dt);
            // a packet goes when its last record is made: records sent..sent+perPacket-1 end at (sent+perPacket)*frame
            while ((sent + perPacket) * frame <= f * dt)
                for (int i = 0; i < perPacket; i++, sent++)
                {
                    st.Receive(RemotePcStatesTests.Rec(2, 0x18, at, new Vector2(0, 1), written));
                    at += new Vector3(0, 7, 0);
                }
            st.Update(dt);
        }
        TestContext.Progress.WriteLine($"walk frame {frame * 1000:0.0} ms written {written * 1000:0} ms, {perPacket} a packet: delay {clock.Delay * 1000:0} ms");
        return clock.Delay;
    }

    [Test]
    public void RecordTimesCutToTheMsDoNotBuildUpAsLateness()
    {
        // 26.3 ms frames are written as 26 ms: summed, the record times fall 11 ms a second behind the reads; that is the
        // sender's clock, not lateness
        Assert.That(DelayAfterWalk(1.0 / 38, 1), Is.EqualTo(0), "a record a packet");
        // four to a packet (the 100 ms flush, trafficoptimizer.cpp:33-63): the delay covers the packet's spread only
        Assert.That(DelayAfterWalk(1.0 / 38, 4), Is.LessThan(0.11), "four records a packet");
    }

    static void Play(RemotePcStates st, SyncRecord r)
    {
        st.Receive(r);
        for (int f = 0; f < 12 && (st.HeldCount > 0 || st.Queued > 0); f++) st.Update(1f / 60);
    }

    [Test]
    public void ASmallCorrectionIsDrawnAwayAndAWarpSnaps()
    {
        var (body, st) = Standing(Delayed(0.1));
        int snaps = st.Snaps;
        Play(st, RemotePcStatesTests.Rec(1, 1, P + new Vector3(60, 0, 0), Vector2.Zero, 0.1f));
        Assert.That(st.Smoothed, Is.EqualTo(1), "a 60-unit drift is drawn away");
        Assert.That(body.Position.X, Is.EqualTo(P.X + 60).Within(0.5f), "the PC is on the sender's point");
        var drawn = body.Position + st.DrawOffset;
        Assert.That(drawn.X, Is.GreaterThan(P.X).And.LessThan(P.X + 60), "and drawn on the way there");
        for (int f = 0; f < 60; f++) st.Update(1f / 60);
        Assert.That(st.DrawOffset, Is.EqualTo(Vector3.Zero), "gone within a second");

        Play(st, RemotePcStatesTests.Rec(1, 1, P + new Vector3(600, 0, 0), Vector2.Zero, 0.1f));
        Assert.That(st.Snaps, Is.EqualTo(snaps + 1), "a warp snaps as in the client");
        Assert.That(st.DrawOffset, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void APcPutElsewhereBetweenFramesDropsItsDrawnStep()
    {
        var (body, st) = Standing(Delayed(0.1));
        Play(st, RemotePcStatesTests.Rec(1, 1, P + new Vector3(60, 0, 0), Vector2.Zero, 0.1f));
        Assume.That(st.DrawOffset, Is.Not.EqualTo(Vector3.Zero));
        body.Position += new Vector3(0, 500, 0);    // a knockback, a seat, a grab
        st.Update(1f / 60);
        Assert.That(st.DrawOffset, Is.EqualTo(Vector3.Zero));
    }

    [Test, Explicit("prints the numbers")]
    public void Table()
    {
        foreach (var (cad, batch) in new[] { (0.1, 0.0), (0.02, 0.1) })
            foreach (var net in new[] { Steady, Jittery[0], Jittery[1], Jittery[2] })
                Both(cad, batch, net);
    }
}
