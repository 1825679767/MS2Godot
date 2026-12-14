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
        quick.Clear();
        quick.UnionWith(new[] { 2, 3, 4 });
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
    [Test]
    public void AnInjectedPressDoesNothingWhileTheWindowHasNoFocus()
    {
        // CInputKeyHandler::InjectKeyPress / MS2InputService::InjectKeyPress: g_bAppActive 0 returns before the inject; the
        // entry still goes to 1 (:5736) and its release (no focus test) drops it at the next tick
        q.AppActive = false;
        q.Queue(2);
        Tick();
        Assert.That(log, Is.Empty, "no press read");
        Assert.That(q.Down(2), Is.False, "nothing recorded");
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "release 2" }));
        Assert.That(q.Empty, Is.True);
        q.AppActive = true;
        q.Queue(2);
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "release 2", "press 2" }), "the focus back: injected again");
    }

    [Test]
    public void AComboKeyIsInjectedAsItsTwoPadKeys()
    {
        // InjectComboKeyPress (ms2inputservice.cpp:558-573): the first pad key, then the second; the combo reads down while both are
        int combo = KeyTable.MakeCombineKey(GamePadKeys.L1, GamePadKeys.South, 0xf0);
        quick.Add(combo);
        q.PadPresent = true;
        q.Queue(combo);
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press " + combo }));
        Assert.That((q.Down(GamePadKeys.L1), q.Down(GamePadKeys.South), q.Down(combo)), Is.EqualTo((true, true, true)));
        Assert.That(q.Down(GamePadKeys.R1), Is.False);
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press " + combo, "release " + combo }));
        Assert.That((q.Down(GamePadKeys.L1), q.Down(GamePadKeys.South), q.Down(combo)), Is.EqualTo((false, false, false)));
    }

    [Test]
    public void APadKeyRecordsOnlyWithAPadAndAMouseKeyNever()
    {
        // InjectSingleKeyPress (:1179-1241): a keyboard key always, a pad button or stick direction only with m_spGamePad,
        // a mouse key (200 up) or 0 / -1 never
        int combo = KeyTable.MakeCombineKey(GamePadKeys.R1, GamePadKeys.North, 0xf1);
        foreach (int k in new[] { combo, GamePadKeys.South, PadInput.LeftStickUp, 0xc8 }) quick.Add(k);
        q.Queue(combo);
        q.Queue(GamePadKeys.South);
        q.Queue(PadInput.LeftStickUp);
        q.Queue(0xc8);
        q.Queue(2);
        Tick();
        Assert.That(log, Is.EqualTo(new[] { "press 2" }), "no pad: only the keyboard key");
        Assert.That((q.Down(combo), q.Down(GamePadKeys.South), q.Down(0xc8)), Is.EqualTo((false, false, false)));
        Assert.That(ClickedKeyQueue.InjectRecords(GamePadKeys.South, true), Is.True);
        Assert.That(ClickedKeyQueue.InjectRecords(PadInput.LeftStickUp, true), Is.True);
        Assert.That(ClickedKeyQueue.InjectRecords(0xa2, true), Is.False, "0xa2 is no button nor stick direction");
        Assert.That(ClickedKeyQueue.InjectRecords(0xc8, true), Is.False);
        Assert.That(ClickedKeyQueue.InjectRecords(0, false), Is.False);
        Assert.That(ClickedKeyQueue.InjectRecords(-1, false), Is.False);
        Assert.That(ClickedKeyQueue.InjectRecords(combo, true), Is.True);
    }
}
