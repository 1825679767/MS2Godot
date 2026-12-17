using System;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The opposite move keys' press order (<see cref="OppositeMoveKeys"/>, <see cref="KeyTable.MoveDirection(Func{long, bool}, ref OppositeMoveKeys, bool)"/>):
/// with the option off the direction is the original's (left over right, up over down, Unk_PCMove::GetMoveDirection);
/// with it on the newer key of a held pair wins and letting it go returns to the other.
/// </summary>
public class OppositeMoveKeysTests
{
    bool l, r, u, d;
    OppositeMoveKeys order;

    bool Down(long action) => action switch
    {
        KeyTable.MoveLeftAction => l, KeyTable.MoveRightAction => r,
        KeyTable.MoveUpAction => u, KeyTable.MoveDownAction => d,
        _ => false,
    };

    (int X, int Y) Read(bool lastWins) => KeyTable.MoveDirection(Down, ref order, lastWins);

    [SetUp]
    public void Reset() { l = r = u = d = false; order = default; }

    [Test]
    public void LeftThenRightMovesRightAndReleasingRightReturnsLeft()
    {
        l = true; Assert.That(Read(true), Is.EqualTo((-1, 0)));
        r = true; Assert.That(Read(true), Is.EqualTo((1, 0)));
        Assert.That(Read(true), Is.EqualTo((1, 0)), "a second read in the same frame agrees");
        r = false; Assert.That(Read(true), Is.EqualTo((-1, 0)));
        r = true; Assert.That(Read(true), Is.EqualTo((1, 0)), "pressing right again makes it the newer one");
        l = false; Assert.That(Read(true), Is.EqualTo((1, 0)));
        l = true; Assert.That(Read(true), Is.EqualTo((-1, 0)));
    }

    [Test]
    public void UpThenDownMovesDownAndReleasingDownReturnsUp()
    {
        u = true; Assert.That(Read(true), Is.EqualTo((0, 1)));
        d = true; Assert.That(Read(true), Is.EqualTo((0, -1)));
        d = false; Assert.That(Read(true), Is.EqualTo((0, 1)));
        d = true; u = false; Assert.That(Read(true), Is.EqualTo((0, -1)));
        u = true; Assert.That(Read(true), Is.EqualTo((0, 1)));
    }

    [Test]
    public void AxesKeepTheirOwnOrder()
    {
        r = true; u = true; Assert.That(Read(true), Is.EqualTo((1, 1)));
        l = true; Assert.That(Read(true), Is.EqualTo((-1, 1)));
        d = true; Assert.That(Read(true), Is.EqualTo((-1, -1)));
        l = false; Assert.That(Read(true), Is.EqualTo((1, -1)));
    }

    [Test]
    public void BothPressedInOneReadKeepTheOriginalPick()
    {
        l = r = u = d = true;
        Assert.That(Read(true), Is.EqualTo((-1, 1)));
    }

    [Test]
    public void OptionOffIsTheOriginalWhateverTheOrder()
    {
        r = true; Read(false);
        l = true; Assert.That(Read(false), Is.EqualTo((-1, 0)));
        d = true; Read(false);
        u = true; Assert.That(Read(false), Is.EqualTo((-1, 1)));
        l = false; u = false; Read(false);
        l = true; Assert.That(Read(false), Is.EqualTo((-1, -1)));
        u = true; Assert.That(Read(false), Is.EqualTo((-1, 1)));
        // the same keys through the original read
        Assert.That(KeyTable.MoveDirection(Down), Is.EqualTo((-1, 1)));
    }

    [Test]
    public void TurningTheOptionOnMidHoldUsesTheOrderAlreadyKept()
    {
        l = true; Read(false);
        r = true; Assert.That(Read(false), Is.EqualTo((-1, 0)));
        Assert.That(Read(true), Is.EqualTo((1, 0)));
    }

    [Test]
    public void ClearForgetsTheHeldKeys()
    {
        l = true; Read(true);
        r = true; Read(true);
        order.Clear();
        Assert.That(Read(true), Is.EqualTo((-1, 0)), "after a block both read as pressed together: the original's pick");
    }

    [Test]
    public void ReleasingBothKeysClearsAxisOrder()
    {
        l = true; Read(true);
        r = true; Assert.That(Read(true), Is.EqualTo((1, 0)));
        u = true; Read(true);
        d = true; Assert.That(Read(true), Is.EqualTo((1, -1)));
        l = r = u = d = false;
        Assert.That(Read(true), Is.EqualTo((0, 0)));
        Assert.That(order, Is.EqualTo(default(OppositeMoveKeys)), "releasing both keys of each axis leaves no stale tie-breaker");
    }

    [Test]
    public void ReadingAllocatesNothing()
    {
        Func<long, bool> down = Down;
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                l = (i & 1) != 0; r = (i & 2) != 0; u = (i & 4) != 0; d = (i & 8) != 0;
                KeyTable.MoveDirection(down, ref order, true);
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.WriteLine($"1000 key reads: {least} bytes");
        Assert.That(least, Is.Zero);
    }
}
