using System.Numerics;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The construction guide's record controller (StatePcGuideObjectController with -optimizeUserSync 1, driven by
/// CGuideObject::vfunc_126, cubecraft_1.cpp:419-447): when a record is made and when it goes out.</summary>
public class GuideSyncRecorderTests
{
    const float Frame = 1f / 64f;   // exact in binary: 100 ms is reached at the 7th frame (109 ms)
    static readonly Vector3 At = new(1500f, 1650f, 350f);
    static readonly Vector3 Up = new(0f, 1f, 0f);

    static StateSync Tick(GuideSyncRecorder r, Vector3 input, bool busy = false, int serverTick = 1000) =>
        r.Tick(Frame, CubeCraftState.GuideFloatState, input, busy, At, 90f, 2, serverTick, out _);

    [Test]
    public void TheFirstRecordGoesOutOnceItIsATrafficLimitOld()
    {
        var r = new GuideSyncRecorder();
        Assert.That(r.Tick(Frame, CubeCraftState.GuideFloatState, Up, false, At, 90f, 2, 1234, out _), Is.Null, "made, not due");
        int sent = 0, at = 0;
        for (int i = 1; i <= 20; i++)
            if (Tick(r, Up) is { } rec)
            {
                sent++;
                if (at == 0) at = i;
                Assert.That(rec.State, Is.EqualTo(0x24));
                Assert.That(rec.Position, Is.EqualTo(new Vector3S(1500, 1650, 350)));
                Assert.That(rec.Rotation, Is.EqualTo(900));
                Assert.That(rec.Rotation2, Is.EqualTo(900));
                Assert.That(rec.Animation, Is.EqualTo(13), "up packs to 13");
                Assert.That(rec.Speed, Is.EqualTo(default(Vector3S)));
                Assert.That(rec.Unknown1, Is.EqualTo(2));
                Assert.That(rec.Unknown3, Is.EqualTo(109), "the record's age in ms");
                Assert.That(rec.SyncNumber, Is.EqualTo(int.MaxValue));
            }
        Assert.That(at, Is.EqualTo(7), "the first frame at 100 ms or more after the record was made");
        Assert.That(sent, Is.EqualTo(1), "an unchanged input does not send the record again");
    }

    [Test]
    public void AChangedInputSendsTheUnsentRecordAtOnce()
    {
        var r = new GuideSyncRecorder();
        Assert.That(Tick(r, Up, serverTick: 50), Is.Null);
        Assert.That(Tick(r, Up), Is.Null);
        var old = r.Tick(Frame, CubeCraftState.GuideFloatState, Vector3.Zero, false, At, 90f, 2, 60, out int tick);
        Assert.That(old, Is.Not.Null, "the input changed before the limit: the current record goes first");
        Assert.That(old.Animation, Is.EqualTo(13));
        Assert.That(tick, Is.EqualTo(50), "the tick the record was made at");
        Assert.That(old.Unknown3, Is.EqualTo(31), "two frames old");
        Assert.That(r.Current.Animation, Is.EqualTo(9), "the new record: no input");
        for (int i = 0; i < 6; i++) Assert.That(Tick(r, Vector3.Zero), Is.Null);
        Assert.That(Tick(r, Vector3.Zero), Is.Not.Null, "the new record goes out at its own limit");
    }

    [Test]
    public void ABusyGuideSendsNoInputAndKeepsItsRecord()
    {
        var r = new GuideSyncRecorder();
        Assert.That(Tick(r, Up, busy: true), Is.Null);
        Assert.That(r.Current.Animation, Is.EqualTo(9), "busy: m_pos3c zero");
        var made = r.Current;
        for (int i = 0; i < 6; i++) Assert.That(Tick(r, Up, busy: true), Is.Null, "the zeroed input is the record's: no new one");
        Assert.That(r.Current, Is.SameAs(made));
        var rec = Tick(r, Up, busy: true);
        Assert.That(rec, Is.SameAs(made), "the busy record goes out at its own limit");
        Assert.That(rec.Animation, Is.EqualTo(9));
        for (int i = 0; i < 20; i++) Assert.That(Tick(r, Up, busy: true), Is.Null, "and not again");
    }

    [Test]
    public void AKeyHeldAgainstTheBuildCellEdgeSendsNoRecordPerFrame()
    {
        var c = CubeLiftStepTests.BuildMode(new CubeLiftStepTests.Owner { Point = CubeLiftStepTests.At(11, 11, 1) }, CubeLiftStepTests.Plot());
        for (int i = 0; i < 600 && System.Math.Abs(c.Guide.RiseSpeed) > 0f; i++) c.FloatStep(1.0 / 60);
        var r = new GuideSyncRecorder();
        StateSync Step(Vector3 input, Vector3 world)
        {
            c.FloatStep(1.0 / 60, input, world);
            return r.Tick(1f / 60f, CubeCraftState.GuideFloatState, input, c.Guide.Busy, c.Guide.Position, 0f, 2, 1000, out _);
        }
        // fly east to the plot's last column and on against it (its halt there is a record without input), let go there,
        // then press the key again: the guide is busy from the first frame, so its record would hold no input
        for (int i = 0; i < 180; i++) Step(Vector3.UnitY, Vector3.UnitX);
        Assert.That(c.Guide.Busy, Is.True, "held against the edge");
        for (int i = 0; i < 20; i++) Step(Vector3.Zero, Vector3.Zero);
        Assert.That(c.Guide.Busy, Is.False);
        int sent = 0;
        for (int i = 0; i < 60; i++)
            if (Step(Vector3.UnitY, Vector3.UnitX) is { } rec)
            {
                sent++;
                Assert.That(rec.Animation, Is.EqualTo(9), "a busy guide's record has no input");
            }
        Assert.That(c.Guide.Busy, Is.True);
        Assert.That(sent, Is.LessThanOrEqualTo(1), "a key pressed again at the edge makes no record each frame");
        // turned back west the guide moves again and a record with the input is made at once
        Step(-Vector3.UnitY, -Vector3.UnitX);
        Assert.That(c.Guide.Busy, Is.False);
        Assert.That(r.Current.Animation, Is.Not.EqualTo(9), "the new record holds the new input");
    }

    [Test]
    public void TheRecorderAllocatesNothing()
    {
        var r = new GuideSyncRecorder();
        for (int i = 0; i < 30; i++) Tick(r, i % 7 == 0 ? Vector3.Zero : Up);
        // the least of a few rounds: the first ones can count the runtime's own (a tier-up of the loop)
        long least = long.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 300; i++) Tick(r, i % 7 == 0 ? Vector3.Zero : Up, busy: i % 11 == 0);
            least = System.Math.Min(least, System.GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
    }
}
