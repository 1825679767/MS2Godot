using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>Math.random draws from one generator shared by every movie and seeded by the clock (Math::random @0x142429fb0).</summary>
public class MathRandomTests
{
    static double[] Draw(Runtime rt, int n)
    {
        var f = (AsFunction)rt.GetProperty(rt.GetClass("Math"), Name.Public("random"));
        return Enumerable.Range(0, n).Select(_ => Rt.ToNumber(f.Call(rt.GetClass("Math"), []))).ToArray();
    }

    [Test]
    public void EachMovieDrawsOtherNumbers()
    {
        double[] a = Draw(new Runtime(), 8), b = Draw(new Runtime(), 8);
        Assert.That(b, Is.Not.EqualTo(a), "a movie opened again repeats the draws of the last one");
        Assert.That(a.Concat(b), Has.All.GreaterThanOrEqualTo(0).And.All.LessThan(1));
    }

    [Test]
    public void DrawsSpreadOverTheWholeRange()
    {
        var tens = Draw(new Runtime(), 20000).GroupBy(d => (int)(d * 10)).ToDictionary(g => g.Key, g => g.Count());
        Assert.That(tens.Keys, Is.EquivalentTo(Enumerable.Range(0, 10)));
        Assert.That(tens.Values, Has.All.InRange(1600, 2400));
    }
}
