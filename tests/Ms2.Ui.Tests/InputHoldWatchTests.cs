using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The watch over what holds the player's input back: a hold that lasts is named once with its time, and a loading lock
/// nobody is left to give back is given back.</summary>
[NonParallelizable]   // FieldMoveCover, KeyInput.Shared and InputBlock's hooks are process-wide
public class InputHoldWatchTests
{
    readonly List<string> log = new();
    KeyInputLayers savedKeys;
    Func<uint> savedFlags;
    Func<bool> savedConnection, savedCamera, savedPhoto;
    bool savedTyping;
    InputHoldWatch watch;

    [SetUp]
    public void SetUp()
    {
        savedKeys = KeyInput.Shared;
        savedFlags = InputBlock.OwnStateFlags;
        savedConnection = InputBlock.ConnectionHeld;
        savedCamera = InputBlock.OwnCameraAllowsMove;
        savedPhoto = InputBlock.PhotoMode;
        savedTyping = InputBlock.TypingGame;
        KeyInput.Shared = new KeyInputLayers();
        InputBlock.OwnStateFlags = () => 0;
        InputBlock.ConnectionHeld = () => false;
        InputBlock.OwnCameraAllowsMove = () => true;
        InputBlock.PhotoMode = () => false;
        InputBlock.TypingGame = false;
        FieldMoveCover.Lower();
        log.Clear();
        watch = new InputHoldWatch { Log = log.Add };
    }

    [TearDown]
    public void TearDown()
    {
        KeyInput.Shared = savedKeys;
        InputBlock.OwnStateFlags = savedFlags;
        InputBlock.ConnectionHeld = savedConnection;
        InputBlock.OwnCameraAllowsMove = savedCamera;
        InputBlock.PhotoMode = savedPhoto;
        InputBlock.TypingGame = savedTyping;
        FieldMoveCover.Lower();
    }

    [Test]
    public void EveryHolderIsSeen()
    {
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.None));
        FieldMoveCover.Raise();
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.LoadingScreen));
        FieldMoveCover.Lower();
        InputBlock.ConnectionHeld = () => true;
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.Connection));
        InputBlock.ConnectionHeld = () => false;
        InputBlock.TypingGame = true;
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.TypingGame));
        InputBlock.TypingGame = false;
        KeyInput.Move(false, 0x4e48);
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.KeyLayers));
        KeyInput.Move(true, 0x4e48);
        InputBlock.OwnStateFlags = () => 0x400;
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.StateFlags));
        InputBlock.OwnStateFlags = () => KeyInputLayers.MoveStateFlag;
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.None), "the key layers' own flag is theirs");
        InputBlock.OwnStateFlags = () => 0;
        InputBlock.OwnCameraAllowsMove = () => false;
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.Camera));
        InputBlock.PhotoMode = () => true;
        Assert.That(InputHoldWatch.Held(), Is.EqualTo(InputHold.None), "the photo mode is the player's own");
    }

    [Test]
    public void AHoldPastTheLimitIsNamedOnceAndItsEndToo()
    {
        InputBlock.OwnStateFlags = () => 0x400;
        for (ulong t = 1000; t <= 61_000; t += 100) watch.Tick(t, false);
        Assert.That(log, Is.EqualTo(new[] { "input held for 20 s by the own character's state flags 0x400" }));
        Assert.That(watch.Any, Is.True);
        InputBlock.OwnStateFlags = () => 0;
        watch.Tick(62_000, false);
        Assert.That(log.Count, Is.EqualTo(2));
        Assert.That(log[1], Is.EqualTo("input hold ended after 61 s: StateFlags"));
        Assert.That(watch.Any, Is.False);
    }

    [Test]
    public void AWindowsHoldIsNamedByItsLayer()
    {
        KeyInput.Shared.Move(false, 0x4e48);
        KeyInput.Shared.Attack(false, 0x4e48);
        watch.Tick(0, false);
        watch.Tick(20_000, false);
        Assert.That(log, Is.EqualTo(new[] { "input held for 20 s by a window (move 0x4e48, attack 0x4e48)" }));
    }

    /// <summary>A channel change that keeps the field holds the input the same way as a lost connection: the line names both.</summary>
    [Test]
    public void AConnectionHoldDoesNotCallAChannelChangeLost()
    {
        InputBlock.ConnectionHeld = () => true;
        watch.Tick(0, false);
        watch.Tick(20_000, false);
        Assert.That(log, Is.EqualTo(new[] { "input held for 20 s by the game connection: lost, or a channel change that keeps the field" }));
    }

    [Test]
    public void ShortHoldsOneAfterTheOtherSayNothing()
    {
        for (ulong t = 0; t < 100_000; t += 1000) watch.Tick(t, true, t / 1000 % 15 == 0 ? InputHold.None : InputHold.LoadingScreen);
        Assert.That(log, Is.Empty);
    }

    [Test]
    public void ALoadingLockWithNothingLeftToEndItIsGivenBack()
    {
        FieldMoveCover.Raise();
        watch.Tick(0, true);
        watch.Tick(5_000, false);
        watch.Tick(5_000 + InputHoldWatch.OrphanMs - 1, false);
        Assert.That(FieldMoveCover.Up, Is.True);
        watch.Tick(5_000 + InputHoldWatch.OrphanMs, false);
        Assert.That(FieldMoveCover.Up, Is.False);
        Assert.That(log, Is.EqualTo(new[] { "input was held by a loading screen that is gone, 8 s after it came up: given back" }));
    }

    [Test]
    public void ALoadingLockThatIsStillDueStaysAndIsOnlyNamed()
    {
        FieldMoveCover.Raise();
        for (ulong t = 0; t <= 60_000; t += 500) watch.Tick(t, t % 5000 != 0);   // a moment without an owner between two is no orphan
        Assert.That(FieldMoveCover.Up, Is.True);
        Assert.That(log.Count, Is.EqualTo(1));
        Assert.That(log[0], Does.StartWith("input held for 20 s by "));
    }

    [Test]
    public void AFrameAllocatesNothing()
    {
        InputBlock.OwnStateFlags = () => 0x400;
        for (ulong t = 0; t < 30_000; t += 100) watch.Tick(t, true);
        // the runtime may make one object of its own while a method gets its optimized code (24 bytes in a thousand frames, seen once):
        // what a frame allocates is there in every round
        long least = long.MaxValue;
        for (ulong round = 0; round < 3; round++)
        {
            long a = GC.GetAllocatedBytesForCurrentThread();
            for (ulong t = 30_000; t < 40_000; t += 10) watch.Tick(round * 10_000 + t, true);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - a);
        }
        Assert.That(least, Is.EqualTo(0));
    }
}
