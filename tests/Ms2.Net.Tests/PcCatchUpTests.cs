using System.Numerics;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The records of the states that send only on a change (<see cref="RemotePcStates.Sparse"/>): the sender fixes the
/// position as it makes one and sends it when it is 100 ms old or replaced (TrafficOptimizer, trafficoptimizer.cpp:33-63),
/// so it is as old as its time. The other player is put where the sender is now, not where it was, and the step is drawn away.
/// </summary>
public class PcCatchUpTests
{
    static readonly Vector3 P = new(100, 200, 0);
    const float Dt = 1f / 60;
    const float G = -3460.2074f;                    // the body's own gravity

    /// <summary>The body's jump height <paramref name="t"/> seconds after its start (RemotePcStatesTests.Body.StartJump).</summary>
    static float Arc(float t) => MathF.Max(0f, MathF.Sqrt(4f * 100f * -G) * t + 0.5f * G * t * t);

    static (RemotePcStatesTests.Body Body, RemotePcStates States) Standing(PlayoutClock clock)
    {
        var body = new RemotePcStatesTests.Body { Position = P };
        var st = new RemotePcStates(body) { Playout = clock };
        st.Spawn();
        for (int f = 0; f < 6; f++) st.Update(Dt);
        st.SequenceEnded(RemotePcStates.ActJumpLand);
        st.Update(Dt);
        return (body, st);
    }

    static PlayoutClock Delayed(double lateness)
    {
        var c = new PlayoutClock();
        for (int k = 0; k < PlayoutClock.Window; k++) c.Sample(lateness);
        c.Tick(10);
        return c;
    }

    static SyncRecord Rec(int state, int sub, Vector3 at, float time) => RemotePcStatesTests.Rec(state, sub, at, Vector2.Zero, time);

    [Test]
    public void AJumpReadLateIsDrawnUpToWhereTheSenderIsInIt()
    {
        var (body, st) = Standing(new PlayoutClock());
        st.Receive(Rec(6, 0x21, P, 0.1f));           // made as the jump began, sent 100 ms later
        st.Update(Dt);
        Assert.That(st.Cur, Is.EqualTo(RemotePcStates.StateJump));
        Assert.That(body.Position.Z, Is.EqualTo(Arc(0.1f + Dt)).Within(8), "as high as the sender is by now");
        Assert.That((body.Position + st.DrawOffset).Z, Is.LessThan(25), "drawn from the ground on, not put up there");
        Assert.That((st.Smoothed, st.Snaps), Is.EqualTo((1, 0)));
        float drawn = 0;
        for (int f = 0; f < 6; f++)
        {
            st.Update(Dt);
            float z = (body.Position + st.DrawOffset).Z;
            Assert.That(z - drawn, Is.InRange(0f, 60f), $"frame {f}: rises without a step");
            drawn = z;
        }
    }

    [Test]
    public void AJumpSentAsItBeginsIsNotMovedOn()
    {
        var (body, st) = Standing(new PlayoutClock());
        st.Receive(Rec(6, 0x21, P, 0f));             // walking left: the record goes out at once
        st.Update(Dt);
        Assert.That(body.Position.Z, Is.EqualTo(Arc(Dt)).Within(1));
        Assert.That((st.Smoothed, st.Snaps, st.DrawOffset), Is.EqualTo((0, 0, Vector3.Zero)));
    }

    [Test]
    public void ARecordInTheMiddleOfAJumpKeepsTheArc()
    {
        // a turn in the air: a second jump record of the same sub, made 0.15 s into the jump and read 0.1 s later
        var (body, st) = Standing(new PlayoutClock());
        st.Receive(Rec(6, 0x21, P, 0f));
        for (int f = 0; f < 15; f++) st.Update(Dt);
        float own = body.Position.Z;
        st.Receive(Rec(6, 0x21, P + new Vector3(0, 0, Arc(0.15f)), 0.1f));
        st.Update(Dt);
        Assert.That(body.Position.Z, Is.EqualTo(Arc(16 * Dt)).Within(12), "on the arc, not back at 0.15 s");
        Assert.That(MathF.Abs((body.Position + st.DrawOffset).Z - own), Is.LessThan(20), "no visible step");
        Assert.That(st.Snaps, Is.EqualTo(0));
        int frames = 16;
        while (st.Cur == RemotePcStates.StateJump && frames < 120) { st.Update(Dt); frames++; }
        float air = 2 * MathF.Sqrt(4f * 100f * -G) / -G;
        Assert.That(frames * Dt, Is.EqualTo(air).Within(0.05f), "lands when the sender does");
    }

    [Test]
    public void TheTimeARecordWasKeptIsNotLateness()
    {
        // ten walk records a frame apart, then a jump and a fall record that each went out 100 ms after they were made: a
        // steady connection, so there is nothing to wait for
        var clock = new PlayoutClock();
        var (_, st) = Standing(clock);
        for (int c = 0; c < 40; c++)
        {
            for (int k = 0; k < 10; k++) { st.Receive(RemotePcStatesTests.Rec(2, 0x18, P, new Vector2(0, 1), 0.017f)); Step(1); }
            Step(6);
            st.Receive(RemotePcStatesTests.Rec(6, 0x21, P, new Vector2(0, 1), 0.1f));
            Step(6);
            st.Receive(RemotePcStatesTests.Rec(5, 0, P, new Vector2(0, 1), 0.1f));
            Step(1);
        }
        Assert.That(clock.Delay, Is.LessThan(0.03), "no buffer for the sender's own wait");

        void Step(int n) { for (int f = 0; f < n; f++) { clock.Tick(Dt); st.Update(Dt); } }
    }

    [Test]
    public void ARecordSentAsItWasMadeIsNotFollowedAtOnce()
    {
        // time 0 on a jump: the next record comes on a change, however long after; it starts a new chain
        var clock = new PlayoutClock();
        var (_, st) = Standing(clock);
        st.Receive(RemotePcStatesTests.Rec(6, 0x21, P, new Vector2(0, 1), 0f));
        long n = clock.Samples;
        for (int f = 0; f < 18; f++) st.Update(Dt);
        st.Receive(RemotePcStatesTests.Rec(6, 0x21, P, new Vector2(0, 1), 0.1f));
        Assert.That(clock.Samples, Is.EqualTo(n), "0.3 s between two jump records is not lateness");
    }

    [TestCase(6, 0x21)]
    [TestCase(5, 0)]
    [TestCase(0x14, 0)]
    [TestCase(0x1b, 0)]
    public void ASmallStepOfAStateSentOnAChangeIsDrawnAway(int state, int sub)
    {
        var (body, st) = Standing(Delayed(0.1));
        var before = body.Position;
        st.Receive(Rec(state, sub, P + new Vector3(60, 0, 0), 0.1f));
        for (int f = 0; f < 12 && st.Smoothed == 0; f++) { before = body.Position + st.DrawOffset; st.Update(Dt); }
        Assert.That((st.Smoothed, st.Snaps), Is.EqualTo((1, 0)));
        Assert.That(MathF.Abs((body.Position + st.DrawOffset - before).X), Is.LessThan(25), "no visible step");
        for (int f = 0; f < 60; f++) st.Update(Dt);
        Assert.That(st.DrawOffset, Is.EqualTo(Vector3.Zero), "and it runs out");
    }

    [TestCase(6, 0x21)]
    [TestCase(5, 0)]
    [TestCase(0x14, 0)]
    [TestCase(0x1b, 0)]
    public void AWarpOfAStateSentOnAChangeSnaps(int state, int sub)
    {
        var (body, st) = Standing(Delayed(0.1));
        st.Receive(Rec(state, sub, P + new Vector3(900, 0, 0), 0.1f));
        for (int f = 0; f < 12 && st.Snaps == 0; f++) st.Update(Dt);
        Assert.That((st.Smoothed, st.Snaps, st.DrawOffset), Is.EqualTo((0, 1, Vector3.Zero)));
        Assert.That(body.Position.X, Is.GreaterThan(P.X + 850), "there at once");
    }

    [Test]
    public void WithoutAPlayoutARecordIsPutOnThePcAsInTheClient()
    {
        var (body, st) = Standing(null);
        st.Receive(Rec(6, 0x21, P, 0.1f));
        st.Update(Dt);
        Assert.That(body.Position.Z, Is.EqualTo(Arc(Dt)).Within(1));
        Assert.That((st.Smoothed, st.DrawOffset), Is.EqualTo((0, Vector3.Zero)));
    }

    [Test]
    public void AVeryOldRecordIsCaughtUpByAtMostItsCap()
    {
        var (body, st) = Standing(new PlayoutClock());
        st.Receive(Rec(6, 0x21, P, 3f));
        st.Update(Dt);
        Assert.That(body.Position.Z, Is.LessThanOrEqualTo(Arc((float)RemotePcStates.MaxCatchUp + Dt) + 12));
    }

    [Test]
    public void ManyPcsCaughtUpAllocateNothingPerFrame()
    {
        const int Pcs = 50, Frames = 600, Every = 6;
        var clock = Delayed(0.05);
        var pcs = new (RemotePcStatesTests.Body Body, RemotePcStates States)[Pcs];
        for (int k = 0; k < Pcs; k++) pcs[k] = Standing(clock);
        var recs = new SyncRecord[Pcs, Frames / Every];
        void Make()
        {
            for (int k = 0; k < Pcs; k++)
                for (int j = 0; j < Frames / Every; j++) recs[k, j] = Rec(0x1b, 0, P, 0.1f);
        }
        void Run()
        {
            for (int f = 0; f < Frames; f++)
            {
                if (f % Every == 0)
                    for (int k = 0; k < Pcs; k++)
                    {
                        var r = recs[k, f / Every];
                        r.Position = pcs[k].Body.Position + new Vector3((f / Every) % 2 == 0 ? 12 : -12, 0, 0);
                        pcs[k].States.Receive(r);
                    }
                for (int k = 0; k < Pcs; k++) pcs[k].States.Update(Dt);
            }
        }
        Make(); Run();
        foreach (var (body, _) in pcs)
        {
            body.Moves.Capacity = body.Moves.Count + 8000; body.MoveFlags.Capacity = body.MoveFlags.Count + 8000;   // the double's own logs
            body.Angles.Capacity = body.Angles.Count + 8000;
        }
        long bytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            Make();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });
        Assert.That(pcs[0].States.Smoothed, Is.GreaterThan(500), "steps drawn away");
        Assert.That(bytes, Is.LessThan(256));
    }
}
