using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>CStateManager's request queue (statemanager.cpp:355-386, :519-560).</summary>
public class SyncRecordQueueTests
{
    static SyncRecord Record(int sub, float time) => new() { Sub = sub, Time = time };

    [Test]
    public void OnlyTheNewestTenthOfASecondIsKept()
    {
        var q = new SyncRecordQueue();
        for (int i = 0; i < 6; i++) q.Push(Record(i, 0.04f));
        Assert.That(q.TakeAll().Select(r => r.Sub), Is.EqualTo(new[] { 4, 5 }), "0.04 + 0.04, a third would pass 0.1");
        Assert.That((q.Count, q.Idle), Is.EqualTo((0, true)));
    }

    [Test]
    public void ARecordIsPlayedOnceAndTheLastOneIsHeldIdle()
    {
        var q = new SyncRecordQueue();
        Assert.That((q.Idle, q.Next(0.02f)), Is.EqualTo((true, (SyncRecord)null)));
        q.Push(Record(1, 0.05f));
        q.Push(Record(2, 0.05f));
        var played = new List<int>();
        for (int i = 0; i < 20; i++) if (q.Next(0.02f) is { } r) played.Add(r.Sub);
        Assert.That(played.Distinct(), Is.EqualTo(new[] { 1, 2 }));
        Assert.That((q.Count, q.Idle), Is.EqualTo((1, true)));
        q.Push(Record(3, 0.05f));
        Assert.That(q.Idle, Is.False);
        Assert.That(q.Next(0.02f)?.Sub, Is.EqualTo(3));
    }
}
