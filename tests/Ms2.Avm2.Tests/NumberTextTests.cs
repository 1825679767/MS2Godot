using System.Globalization;
using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>A Number's text is the client's (@0x142525f20): %.16g and its two rules after it.</summary>
public class NumberTextTests
{
    [TestCase(1.1 + 2.2, "3.3")]
    [TestCase(0.1 * 3, "0.3")]
    [TestCase(-2.5, "-2.5")]
    [TestCase(1.0 / 3, "0.3333333333333333")]
    [TestCase(200.0 / 3, "66.66666666666667")]
    [TestCase(0.0001, "0.0001")]
    [TestCase(0.05, "0.05")]
    [TestCase(12.05, "12.05")]
    [TestCase(1.205, "1.2")]
    [TestCase(1.25, "1.25")]
    [TestCase(1e-5, "1e-5")]
    [TestCase(1.5e-5, "0.000015")]
    [TestCase(-1.5e-6, "-0.0000015")]
    [TestCase(1.5e-7, "1.5e-7")]
    [TestCase(1e21, "1e+21")]
    [TestCase(-1.25e100, "-1.25e+100")]
    [TestCase(9007199254740991, "9007199254740991")]
    [TestCase(123456789012345680000.0, "123456789012345683968")]
    [TestCase(4294967295, "4294967295")]
    [TestCase(-2147483648, "-2147483648")]
    [TestCase(-0.0, "0")]
    [TestCase(double.NaN, "NaN")]
    [TestCase(double.PositiveInfinity, "Infinity")]
    [TestCase(double.NegativeInfinity, "-Infinity")]
    public void Text(double d, string want) => Assert.That(Rt.ToString(d), Is.EqualTo(want));

    [Test]
    public void OnlyTheTextIsAllocated()
    {
        double[] all = [3.3, 1.5e-5, 1.5e-7, 66.66666666666667, 9007199254740991];
        foreach (var d in all) Rt.NumberToString(d);
        // what a window allocates beyond the texts themselves (each window adds up its own)
        long Window()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long text = 0;
            for (int i = 0; i < 1000; i++) foreach (var d in all) text += 22 + 2 * Rt.NumberToString(d).Length + 7 & ~7;
            return GC.GetAllocatedBytesForCurrentThread() - before - text;
        }
        Assert.That(Alloc.Least(Window), Is.LessThanOrEqualTo(1000));
    }
}
