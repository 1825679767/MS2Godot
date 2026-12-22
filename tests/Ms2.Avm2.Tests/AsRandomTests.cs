using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>The client's generator (SeedRandom @0x1425e5130, NextRandom @0x1425e5080) against values worked out apart from this code.</summary>
public class AsRandomTests
{
    [Test]
    public void ASeedGivesTheClientsSequence()
    {
        var r = new AsRandom(12345);
        Assert.That(Enumerable.Range(0, 12).Select(_ => r.Next()), Is.EqualTo(new uint[]
        {
            870853078, 812251510, 3461785441, 77165296, 29969263, 79489770,
            3800733196, 3720437869, 1833809203, 2228705421, 2693794203, 4103955923,
        }));
    }

    [Test]
    public void ARuntimeWithASeededGeneratorRepeats()
    {
        static object First() { var rt = new Runtime { Random = new AsRandom(7) }; return ((AsFunction)rt.GetProperty(rt.GetClass("Math"), Name.Public("random"))).Call(rt.GetClass("Math"), []); }
        Assert.That(First(), Is.EqualTo(First()));
    }

    [Test]
    public void ZeroSeedStillDraws() => Assert.That(Enumerable.Repeat(new AsRandom(0), 4).Select(r => r.Next()).Distinct().Count(), Is.EqualTo(4));
}
