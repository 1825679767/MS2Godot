using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Unit, allocation-guard, and real-data tests for <see cref="LoadingTipRotator"/>
/// (client CLoadingDescriptionTable::GetRandomTip, loadingdescription.cpp:119-158 @0x14144e640).
/// </summary>
[DataFixture]
public class LoadingTipRotatorTests
{
    [Test]
    public void NoProviderShowsNoTipAndStaysInactive()
    {
        var r = new LoadingTipRotator();
        Assert.That(r.Start(null), Is.EqualTo(""));
        Assert.That(r.Active, Is.False);
        Assert.That(r.Current, Is.EqualTo(""));
        Assert.That(r.Advance(10.0), Is.False);
        Assert.That(r.Current, Is.EqualTo(""));
    }

    [Test]
    public void EmptyInitialTipClearsProviderSoAdvanceNeverPollsAgain()
    {
        int calls = 0;
        var r = new LoadingTipRotator(8.0);
        // First 4 calls (Start's retry loop) return "", any later call would return a non-empty tip if polled again.
        string first = r.Start(() => ++calls <= 4 ? "" : "late-tip");
        Assert.That(first, Is.EqualTo(""));
        Assert.That(r.Active, Is.False);
        int callsAfterStart = calls;

        Assert.That(r.Advance(10.0), Is.False, "inactive rotator must not rotate");
        Assert.That(calls, Is.EqualTo(callsAfterStart), "Start must clear pick when initial tip is empty");
        Assert.That(r.Current, Is.EqualTo(""));
    }

    [Test]
    public void RotatesOnIntervalAndAvoidsConsecutiveDuplicate()
    {
        string[] pool = { "synthetic-tip-1", "synthetic-tip-2", "synthetic-tip-3" };
        int calls = 0;
        // returns pool[0] twice first, then pool[1], then pool[2] to verify duplicate retry
        string[] seq = { pool[0], pool[0], pool[1], pool[1], pool[2] };
        var r = new LoadingTipRotator(8.0);

        string first = r.Start(() => seq[calls++ % seq.Length]);
        Assert.That(first, Is.EqualTo(pool[0]));
        Assert.That(r.Active, Is.True);

        Assert.That(r.Advance(4.0), Is.False);
        Assert.That(r.Advance(3.9), Is.False);
        Assert.That(r.Current, Is.EqualTo(pool[0]));

        Assert.That(r.Advance(0.2), Is.True, "rotates after 8.0s elapsed");
        Assert.That(r.Current, Is.EqualTo(pool[1]), "retried past duplicate pool[0]");

        Assert.That(r.Advance(7.9), Is.True, "carries remainder 0.1s so 0.1 + 7.9 = 8.0s");
        Assert.That(r.Current, Is.EqualTo(pool[2]));

        r.Stop();
        Assert.That(r.Active, Is.False);
        Assert.That(r.Current, Is.EqualTo(""));
        Assert.That(r.Advance(20.0), Is.False);
    }

    [Test]
    public void IntermediateFramesAllocateZeroBytes()
    {
        var r = new LoadingTipRotator(8.0);
        int n = 0;
        r.Start(() => (n++ & 1) == 0 ? "a" : "b");

        // Warm up JIT
        for (int i = 0; i < 10; i++) r.Advance(0.016);

        // the timer runs on and a tip is made at 8.0 s: the 400 frames are cut into 5 parts, not run again
        long alloc = Alloc.LeastOfParts(5, _ =>
        {
            for (int i = 0; i < 80; i++)
                r.Advance(0.016); // 400 * 0.016 = 6.4s < 8.0s
        });

        Assert.That(alloc, Is.EqualTo(0), $"expected 0 bytes allocated across 400 intermediate frames, got {alloc}");
    }

    [Test]
    [GameData]
    public void RealPackSetProducesAndRotatesTips()
    {
        var packs = new PackSet(DataSets.Dir());
        string lang = packs.Exists("Xml", "string/en/loadingdescription.xml") ? "en" : "kr";
        var text = new GameStrings(packs, lang);
        var table = new LoadingTipTable(packs, text, new ReservedWords(text, null));
        Assert.That(table.Count, Is.GreaterThan(1), "pack set should provide multiple loading tips");

        var rng = new Random(12345);
        var now = new DateTime(2026, 6, 1, 12, 0, 0);
        var r = new LoadingTipRotator(LoadingTipRotator.DefaultIntervalSeconds);
        string first = r.Start(() => table.Pick(rng, now));
        Assert.That(r.Active, Is.True);
        Assert.That(first, Is.Not.Empty);

        Assert.That(r.Advance(7.5), Is.False);
        Assert.That(r.Current, Is.EqualTo(first));

        Assert.That(r.Advance(1.0), Is.True);
        Assert.That(r.Current, Is.Not.Empty);
        Assert.That(r.Current, Is.Not.EqualTo(first), "rotation picks a different tip when multiple tips exist");
    }
}
