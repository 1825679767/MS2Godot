using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Unk_NetworkLatency (networkservice.cpp:1229-1258) and its use by the time sync commands 0 and 1 (:756-779).</summary>
public class TimeSyncLatencyTests {
    MsTime.State savedZone;
    [SetUp] public void SaveZone() => savedZone = MsTime.Save();
    [TearDown] public void RestoreZone() => MsTime.Restore(savedZone);

    [Test]
    public void TheStatisticsCoverTheLastFiveRoundTripsBySequence() {
        var l = new TimeSyncLatency();
        Assert.That((l.Minimum, l.Maximum, l.Average), Is.EqualTo((0, 0, 0)));
        l.Sent(1, 1000); l.Received(1, 1030);
        Assert.That((l.Minimum, l.Maximum, l.Average), Is.EqualTo((30, 30, 30)));
        // round trips 30, 10, 50, 20, 40, 60 for sequences 1..6: the sixth drops sequence 1's sample
        uint[] trips = { 10, 50, 20, 40, 60 };
        for (uint i = 0; i < trips.Length; i++) { l.Sent(i + 2, 2000 + i * 100); l.Received(i + 2, 2000 + i * 100 + trips[i]); }
        Assert.That((l.Minimum, l.Maximum, l.Average), Is.EqualTo((10, 60, (10 + 50 + 20 + 40 + 60) / 5)));
    }

    [Test]
    public void AnAnswerWithNoRequestChangesNothingAndResetClears() {
        var l = new TimeSyncLatency();
        l.Sent(3, 500); l.Received(3, 520);
        l.Received(9, 900);                              // never sent: start 0, the client returns
        l.Received(3, 900);                              // already taken
        Assert.That((l.Minimum, l.Maximum, l.Average), Is.EqualTo((20, 20, 20)));
        l.Sent(4, 600);
        l.Reset();
        Assert.That((l.Minimum, l.Maximum, l.Average), Is.EqualTo((0, 0, 0)));
        l.Received(4, 700);                              // Reset also forgot the request
        Assert.That(l.Average, Is.EqualTo(0));
    }

    [Test]
    public void TheLastAnsweredRequestIsKnownAlsoAfterAReset() {
        var l = new TimeSyncLatency();
        Assert.That(l.Answered, Is.Zero);
        l.Sent(3, 500); l.Sent(4, 510);
        l.Received(4, 520); Assert.That(l.Answered, Is.EqualTo(4));
        l.Received(3, 530); Assert.That(l.Answered, Is.EqualTo(4), "an older one after it");
        l.Reset(); Assert.That(l.Answered, Is.EqualTo(4));
        l.Received(5, 540); Assert.That(l.Answered, Is.EqualTo(5), "asked before the reset");
    }

    static ByteReader Sync(byte cmd, int sequence, int tick = 0) {
        var w = new ByteWriter();
        w.WriteByte(cmd); w.WriteInt(tick); w.WriteLong(0); w.WriteInt(0); w.WriteByte(0);
        if (cmd == 0) w.WriteInt(sequence);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    /// <summary>The game thread reads the server tick while the net thread takes the next sync: it gets the old base or the new one,
    /// never the new server tick with the old local one. The clock, which the sync reads in between, stands in for the game thread.</summary>
    [Test]
    public void TheServerTickReadDuringALaterSyncIsNeverAMixOfTwoBases() {
        long now = 1000;
        ClientSession s = null;
        var seen = new List<int>();
        bool watch = false;
        s = new ClientSession(new MapleChannel(new MemoryStream())) { Clock = () => {
            if (watch) { watch = false; seen.Add(s.ServerTick); watch = true; }
            return now;
        } };
        s.ApplyTimeSync(Sync(1, 0, 50_000));
        now = 11_000;
        watch = true;
        s.ApplyTimeSync(Sync(1, 0, 60_003));
        watch = false;
        Assert.That(seen, Is.Not.Empty);
        Assert.That(seen, Is.All.InRange(60_000, 60_003));
        Assert.That(s.ServerTick, Is.EqualTo(60_003));
    }

    [Test]
    public void ACommandZeroAnswerGivesTheRequestsRoundTripAndCommandOneResetsIt() {
        long now = 0;
        var s = new ClientSession(new MapleChannel(new MemoryStream())) { Clock = () => now };
        now = 5;                                         // a request sent at tick 0 counts as never sent, as in the client
        var req = s.NextTimeSyncRequest();
        now = 45;
        Assert.That(s.ApplyTimeSync(Sync(0, req.Sequence)), Is.False);
        Assert.That(s.Latency.Average, Is.EqualTo(40));
        Assert.That(s.NextTimeSyncRequest().Sequence, Is.EqualTo(req.Sequence + 1));
        Assert.That(s.ApplyTimeSync(Sync(1, 0)), Is.True);
        Assert.That(s.Latency.Average, Is.EqualTo(0));
    }
}
