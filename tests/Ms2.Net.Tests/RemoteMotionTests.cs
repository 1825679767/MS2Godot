using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The extension RemoteMotion (docs/server-extensions.md): the early copy of a movement record, as packets
/// (<see cref="RemoteMotionOut"/>, <see cref="RemoteMotionIn"/>) and in the other player's queue
/// (<see cref="RemotePcStates.ReceiveEarly"/>).
/// </summary>
public class RemoteMotionTests
{
    static readonly Vector3 P = new(100, 200, 0);
    const float Dt = 1f / 60;
    const int Id = 15040952;

    static readonly ExtensionSet Agreed = ExtensionSet.Of(ServerExtension.RemoteMotion);

    static StateSync Wire(byte state = 6, short time = 0) => new()
    {
        State = state, SubState = 0x21, Position = new Vector3S(100, 200, 300), Rotation = 450, Rotation2 = 450,
        Unknown1 = 2, Unknown3 = time, SyncNumber = 0x7fffffff,
    };

    static byte[] Bytes(Action<ByteWriter> write) { var w = new ByteWriter(); write(w); return w.ToArray(); }

    static byte[] Relay(StateSync rec, bool ride, ProtocolProfile profile) => Bytes(w =>
    {
        w.WriteByte((byte)ExtensionCommand.RemoteMotion);
        w.WriteBool(ride);
        w.WriteInt(Id);
        if (profile.IsGms2) rec.WriteGms2(w); else rec.Write(w);
    });

    static IEnumerable<ProtocolProfile> Profiles() { yield return ProtocolProfile.Kms2525; yield return ProtocolProfile.Gms2; }

    [TestCaseSource(nameof(Profiles))]
    public void TheEarlyCopyIsWrittenInTheConnectionsRecordLayout(ProtocolProfile profile)
    {
        var bytes = Bytes(w => new RemoteMotionOut(Wire(), 123456, 7, true).Write(w, profile));
        var record = Bytes(w => { if (profile.IsGms2) Wire().WriteGms2(w); else Wire().Write(w); });
        Assert.That(bytes[..3], Is.EqualTo(new byte[] { 4, 1, 7 }), "command, ride, sync number");
        Assert.That(bytes[3..^4], Is.EqualTo(record));
        Assert.That(BitConverter.ToInt32(bytes, bytes.Length - 4), Is.EqualTo(123456));
        var back = RemoteMotionOut.Read(new ByteReader(bytes), profile);
        Assert.That((back.Tick, back.SyncNumber, back.Ride, back.Record.State), Is.EqualTo((123456, (byte)7, true, (byte)6)));
    }

    [TestCaseSource(nameof(Profiles))]
    public void OnlyAnAgreedConnectionTakesOne(ProtocolProfile profile)
    {
        var p = new RawPacket(profile.Number(Inbound.Extension), Relay(Wire(), false, profile));
        Assert.That(RemoteMotionIn.Accept(ExtensionSet.Empty, p, profile), Is.Null);
        Assert.That(RemoteMotionIn.Accept(ExtensionSet.Of(ServerExtension.ChannelLoad, ServerExtension.WebLogin), p, profile), Is.Null);
        Assert.That(ChannelLoadAnswer.Accept(ExtensionSet.Implemented, p), Is.Null, "not a channel load");
        var m = RemoteMotionIn.Accept(Agreed, p, profile);
        Assert.That((m.ObjectId, m.Ride, m.Record.State), Is.EqualTo((Id, false, (byte)6)));
        var load = new RawPacket(profile.Number(Inbound.Extension), Bytes(w => new ChannelLoadAnswer(new Dictionary<int, int> { [1] = 5 }).Write(w)));
        Assert.That(RemoteMotionIn.Accept(ExtensionSet.Implemented, load, profile), Is.Null, "another command");
    }

    [Test]
    public void ACutShortOrLongOneDoesNotRead()
    {
        var whole = Relay(Wire(), false, ProtocolProfile.Kms2525);
        ushort op = ProtocolProfile.Kms2525.Number(Inbound.Extension);
        Assert.That(() => RemoteMotionIn.Accept(Agreed, new RawPacket(op, whole[..^1]), ProtocolProfile.Kms2525), Throws.Exception);
        Assert.That(() => RemoteMotionIn.Accept(Agreed, new RawPacket(op, whole.Append((byte)0).ToArray()), ProtocolProfile.Kms2525), Throws.Exception);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TheTrackerHandsItOnAsAnEarlyMove(bool ride)
    {
        var profile = ProtocolProfile.Kms2525;
        var tracker = new FieldTracker { Profile = profile, Time = 1.5 };
        FieldTrackerSeed.AddUser(tracker, Id, "Mover");
        tracker.InboundEarly(new RemoteMotionIn(Id, Wire(), ride));
        tracker.InboundEarly(new RemoteMotionIn(Id + 1, Wire(), ride));   // nobody of that id in the field
        tracker.Inbound(new RawPacket(profile.Number(ride ? Inbound.RideSync : Inbound.UserSync),
            Bytes(w => { w.WriteInt(Id); w.WriteByte(1); Wire(time: 100).Write(w); })));
        var moved = tracker.Events.OfType<UserMovedEvent>().ToList();
        Assert.That(moved.Select(m => (m.ObjectId, m.Early, m.Ride)), Is.EqualTo(new[] { (Id, true, ride), (Id, false, ride) }));
        Assert.That(SyncRecord.From(moved[0].Record, profile).SameButTime(SyncRecord.From(moved[1].Record, profile)), Is.True,
            "a record and its early copy differ in the time only");
    }

    // ---- the queue -------------------------------------------------------------------------------------------------

    static (RemotePcStatesTests.Body Body, RemotePcStates States) Standing(bool playout = true)
    {
        var body = new RemotePcStatesTests.Body { Position = P };
        var st = new RemotePcStates(body) { Playout = playout ? new PlayoutClock() : null };
        st.Spawn();
        for (int f = 0; f < 6; f++) st.Update(Dt);
        st.SequenceEnded(RemotePcStates.ActJumpLand);
        st.Update(Dt);
        return (body, st);
    }

    static SyncRecord Rec(int state, int sub, Vector3 at, float time, float yaw = 0) => RemotePcStatesTests.Rec(state, sub, at, Vector2.Zero, time, yaw);

    static void Run(RemotePcStates st, int frames) { for (int f = 0; f < frames; f++) st.Update(Dt); }

    // Every state whose record waits for the next one: jump, fall, dash, swim, swim dash, ladder, rope, climb, land
    [TestCase(RemotePcStates.StateJump, 0x21)]
    [TestCase(RemotePcStates.StateFall, 0)]
    [TestCase(RemotePcStates.StateDash, 0)]
    [TestCase(RemotePcStates.StateSwim, 0)]
    [TestCase(RemotePcStates.StateLadder, 0)]
    [TestCase(RemotePcStates.StateGlide, 0)]
    [TestCase(RemotePcStates.StateLand, 0)]
    public void TheRecordAfterItsEarlyCopyIsNotPlayedAgain(int state, int sub)
    {
        var (early, es) = Standing();
        es.ReceiveEarly(Rec(state, sub, P, 0));
        es.Update(Dt);
        Run(es, 6);
        var (alone, st) = Standing();
        st.Receive(Rec(state, sub, P, 0));
        st.Update(Dt);
        Run(st, 6);
        es.Receive(Rec(state, sub, P, 0.1f));
        Assert.That(es.Queued, Is.Zero.Or.EqualTo(st.Queued), "the record itself is not queued");
        for (int f = 0; f < 30; f++)
        {
            es.Update(Dt); st.Update(Dt);
            Assert.That((es.Cur, early.Position), Is.EqualTo((st.Cur, alone.Position)), $"frame {f}");
        }
        Assert.That(es.Snaps, Is.EqualTo(st.Snaps));
    }

    [Test]
    public void AnEarlyJumpStartsWithTheSendersNotAHundredMsLater()
    {
        var (_, st) = Standing();
        st.ReceiveEarly(Rec(RemotePcStates.StateJump, 0x21, P, 0));
        st.Update(Dt);
        Assert.That(st.Cur, Is.EqualTo(RemotePcStates.StateJump));
        Assert.That((st.Smoothed, st.Snaps, st.DrawOffset), Is.EqualTo((0, 0, Vector3.Zero)), "nothing to catch up");
    }

    [Test]
    public void AnotherRecordThanTheCopysIsPlayed()
    {
        // the copy's own record never came (its sender was put elsewhere, or the copy was the last of a dead link)
        var (body, st) = Standing();
        var (_, plain) = Standing();
        st.ReceiveEarly(Rec(RemotePcStates.StateJump, 0x21, P, 0));
        plain.Receive(Rec(RemotePcStates.StateJump, 0x21, P, 0));
        st.Update(Dt); plain.Update(Dt);
        var far = P + new Vector3(900, 0, 0);
        st.Receive(Rec(RemotePcStates.StateIdle, 0, far, 0));
        plain.Receive(Rec(RemotePcStates.StateIdle, 0, far, 0));
        Run(st, 2); Run(plain, 2);
        Assert.That(Vector2.Distance(new(body.Position.X, body.Position.Y), new(far.X, far.Y)), Is.LessThan(1), "a teleport is not drawn as a move");
        Assert.That((st.DrawOffset, st.Cur), Is.EqualTo((Vector3.Zero, plain.Cur)), "as without the copy");
    }

    [Test]
    public void ACopyIsMatchedOnceOnly()
    {
        var (_, st) = Standing(playout: false);
        st.ReceiveEarly(Rec(RemotePcStates.StateJump, 0x21, P, 0));
        st.Update(Dt);
        st.Receive(Rec(RemotePcStates.StateJump, 0x21, P, 0.1f));
        int before = st.Queued;
        st.Receive(Rec(RemotePcStates.StateJump, 0x21, P, 0.1f));   // a second, equal jump
        Assert.That(st.Queued, Is.EqualTo(before + 1));
    }

    [Test]
    public void ACopyWhoseRecordWentOutAsTheMountsIsForgotten()
    {
        // the player mounts between the copy and its record: the next foot record comes after the dismount
        var (_, st) = Standing(playout: false);
        st.ReceiveEarly(Rec(RemotePcStates.StateJump, 0x21, P, 0));
        st.Update(Dt);
        st.RideOn(new RemotePcStates(new RemotePcStatesTests.Body { Position = P }), 100, 100);
        st.Update(Dt);
        st.RideOff(true, 100, 100);
        st.Update(Dt);
        int before = st.Queued;
        st.Receive(Rec(RemotePcStates.StateJump, 0x21, P, 0.1f));
        Assert.That(st.Queued, Is.EqualTo(before + 1), "a new jump, not the old copy's record");
    }

    [Test]
    public void ACopyTheHitRefusedLeavesTheRecordToBePlayed()
    {
        var (_, st) = Standing(playout: false);
        st.ChangeState(RemotePcStates.StateHit);
        Assume.That(st.TakesRecords, Is.False);
        st.ReceiveEarly(Rec(RemotePcStates.StateIdle, 0, P, 0));
        st.Update(Dt);
        Assume.That(st.Cur, Is.EqualTo(RemotePcStates.StateHit));
        st.SetTakesRecords(true);                        // the server's word that the hit is over
        st.Receive(Rec(RemotePcStates.StateIdle, 0, P, 0.1f));
        Run(st, 3);
        Assert.That(st.Cur, Is.EqualTo(RemotePcStates.StateIdle), "its state is not lost with the copy");
    }

    [Test]
    public void ADeathOrAWarpBetweenTheCopyAndTheRecordDoesNotMoveThePcBack()
    {
        var (body, st) = Standing();
        st.ReceiveEarly(Rec(RemotePcStates.StateJump, 0x21, P, 0));
        st.Update(Dt);
        var there = P + new Vector3(3000, 0, 0);
        body.Position = there;                           // the server put it elsewhere
        st.Receive(Rec(RemotePcStates.StateJump, 0x21, P, 0.1f));
        Run(st, 3);
        Assert.That(MathF.Abs(body.Position.X - there.X), Is.LessThan(1), "the old record is not played after the warp");
        Assert.That(st.DrawOffset, Is.EqualTo(Vector3.Zero));
    }

    [Test, NonParallelizable]
    public void TheCopysPathAllocatesNothingInTheQueue()
    {
        var (_, st) = Standing();
        var recs = new SyncRecord[64];
        for (int i = 0; i < recs.Length; i++) recs[i] = Rec(RemotePcStates.StateSwim, 0, P, i % 2 == 0 ? 0 : 0.1f, yaw: i / 2 % 2 * 10);
        void Go() { for (int i = 0; i < recs.Length; i += 2) { st.ReceiveEarly(recs[i]); st.Update(Dt); st.Receive(recs[i + 1]); st.Update(Dt); } }
        Go(); Go();
        // alloc-window: one pass of the records through the queue, which grows once and takes them in order, so it is not run again; the limit is 8 KiB
        long a = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < recs.Length; i += 2) { st.ReceiveEarly(recs[i]); st.Receive(recs[i + 1]); }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - a, Is.LessThan(8192), "only the queue's own growth");
    }
}
