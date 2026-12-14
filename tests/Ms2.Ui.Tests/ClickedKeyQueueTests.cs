using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// WorldService m_9d0, the clicked keys: FUN_141bc9fd0 (worldservice_1.cpp:724) queues, FUN_141bcd960
/// (worldservice_1.cpp:5722-5745) injects a press at the next tick and a release at the one after, over the keys in order.
/// </summary>
public class ClickedKeyQueueTests
{
    readonly List<string> log = new();
    readonly HashSet<int> physical = new();
    readonly HashSet<int> quick = new() { 2, 3, 4 };
    ClickedKeyQueue q;
    Func<int, bool> down, isQuick;
    Action<int> press, release;

    [SetUp]
    public void SetUp()
    {
        log.Clear();
        physical.Clear();
        q = new ClickedKeyQueue();
        down = k => physical.Contains(k) || q.Down(k);
        isQuick = quick.Contains;
        press = k => log.Add("press " + k);
        release = k => log.Add("release " + k);
    }

    void Tick() => q.Tick(down, isQuick, press, release);

    [Test]
    public void AClickedKeyIsDownForOneTick()
    {
        q.Queue(2);
        Assert.That(q.Down(2), Is.False, "queued, not injected until the tick");
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 2" }));
        Assert.That(q.Down(2), Is.True, "injected down");
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 2", "release 2" }));
        Assert.That(q.Down(2), Is.False);
        Assert.That(q.Empty, Is.True);
        Tick();
        Assert.That(log, Has.Count.EqualTo(2), "nothing left");
    }

    [Test]
    public void KeysGoInAscendingOrderAndAQueuedKeyOnce()
    {
        q.Queue(4);
        q.Queue(2);
        q.Queue(4);   // SetAt: one entry
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 2", "press 4" }));
    }

    [Test]
    public void AKeyDownAlreadyIsDroppedUnlessAQuickSlotOrPrintScreenKey()
    {
        // :5737-5741: IsKeyDown && key != 0x75 && !IsQuickSlotKey drops it without a press or a release
        physical.Add(9);
        physical.Add(3);
        physical.Add(ClickedKeyQueue.PrintScreenKey);
        q.Queue(9);
        q.Queue(3);
        q.Queue(ClickedKeyQueue.PrintScreenKey);
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 3", "press " + ClickedKeyQueue.PrintScreenKey }));
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 3", "press " + ClickedKeyQueue.PrintScreenKey, "release 3", "release " + ClickedKeyQueue.PrintScreenKey }));
    }

    [Test]
    public void AKeyQueuedAgainWhileDownIsPressedAgainBeforeItsRelease()
    {
        q.Queue(2);
        Tick();
        q.Queue(2);   // SetAt(key, 0) over the 1
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 2", "press 2" }));
        Assert.That(q.Down(2), Is.True);
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 2", "press 2", "release 2" }));
    }

    [Test]
    public void ATickAllocatesNothing()
    {
        int presses = 0, releases = 0;
        Func<int, bool> up = _ => false;
        Action<int> p = _ => presses++, r = _ => releases++;
        q.Queue(2);
        q.Queue(3);
        q.Tick(up, isQuick, p, r);
        q.Tick(up, isQuick, p, r);
        // the least of three rounds: a round's first pass may meet the JIT's tier-up
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                q.Queue(3);
                q.Queue(2);
                q.Tick(up, isQuick, p, r);
                q.Tick(up, isQuick, p, r);
            }
            for (int i = 0; i < 100; i++) q.Tick(up, isQuick, p, r);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
        Assert.That((presses, releases), Is.EqualTo((602, 602)));
    }
}
