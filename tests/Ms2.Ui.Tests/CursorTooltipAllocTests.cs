using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The bytes the cursor and tooltip options' per-event checks allocate: the release's keep check, the system cursor's mode,
/// the tooltip delay's wait (all nothing), and a release over no mouse pick, which only plays the movie's hand and "up"
/// (nothing asked of the movie besides).
/// </summary>
[NonParallelizable]
[DataFixture]
public class CursorTooltipAllocTests
{
    [TearDown]
    public void Clear() => UiHost.MouseCursor = null;

    [Test]
    public void TheOptionChecksAllocateNothing()
    {
        int any = 0;
        long Run()
        {
            long b = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                if (MouseCursorController.KeepOnRelease(i % 12, i & 1)) any++;
                var m = SystemCursorShapes.Mode((i & 1) == 0, (i & 2) == 0, (i & 4) == 0, (i & 8) == 0, i % 12);
                if (m.Movie) any++;
                if (TooltipDelay.Wait(i % 3, i % 400) is { } w && w > 0) any++;
            }
            return GC.GetAllocatedBytesForCurrentThread() - b;
        }
        Run();
        Assert.That(Run(), Is.Zero, "KeepOnRelease, SystemCursorShapes.Mode, TooltipDelay.Wait");
        Assert.That(any, Is.Positive);
    }

    static readonly object[] Hand = { (uint)MouseCursorController.Hand }, Up = { "up" };

    /// <summary>A release over no pick (the field's hover check found none) sets the hand and plays "up" without first asking
    /// the movie its shown type: it allocates no more than those two calls.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AReleaseOverNoPickOnlyPlaysTheHand(string env)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var c = new MouseCursorController();
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
        h.Load();
        for (int i = 0; i < 5 && !c.Ready; i++) p.Tick();
        Assert.That(c.Ready, Is.True, "initializeClass(root, cursor)");
        c.HoverKind = 0;

        long Measure(Action a)
        {
            long best = long.MaxValue;
            for (int pass = 0; pass < 5; pass++)
            {
                long b = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++) a();
                best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - b);
            }
            return best;
        }
        long release = Measure(c.MouseUp);
        long calls = Measure(() => { c.Call("fireCursorEvent", Hand); c.Call("fireCursorMouseEvent", Up); });
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Hand));
        Assert.That(release, Is.LessThanOrEqualTo(calls), $"100 releases {release} B, the two calls 100 times {calls} B");
    }
}
