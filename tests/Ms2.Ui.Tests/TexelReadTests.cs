using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[TestFixture]
public class TexelReadTests
{
    // blue 0 and 255 in the first row, 255 and 0 in the second
    static readonly byte[] Picture = { 9, 9, 0, 9, 9, 255, 9, 9, 255, 9, 9, 0 };

    static float Blue(float u, float v, bool clamp = true, bool linear = true) => TexelRead.Blue(Picture, 2, 2, u, v, clamp, clamp, linear);

    [Test]
    public void ATexelsMiddleIsTheTexel([Values] bool linear, [Values] bool clamp)
    {
        Assert.That(new[] { Blue(0.25f, 0.25f, clamp, linear), Blue(0.75f, 0.25f, clamp, linear), Blue(0.25f, 0.75f, clamp, linear), Blue(0.75f, 0.75f, clamp, linear) },
            Is.EqualTo(new[] { 0f, 1f, 1f, 0f }), "the first row is at v 0");
    }

    [Test]
    public void BetweenTexelsTheFilterDecides()
    {
        Assert.That(Blue(0.4f, 0.25f), Is.EqualTo(0.3f).Within(1e-5));
        Assert.That(Blue(0.4f, 0.25f, linear: false), Is.Zero);
        Assert.That(Blue(0.5f, 0.5f), Is.EqualTo(0.5f).Within(1e-5));
    }

    [Test]
    public void TheEdgeIsHeldOrWrapped()
    {
        Assert.That((Blue(1.5f, 0.25f), Blue(-3, 0.25f), Blue(1, 0.25f, linear: false)), Is.EqualTo((1f, 0f, 1f)));
        Assert.That(Blue(1.25f, 0.25f, clamp: false), Is.Zero, "the place a whole picture on");
        Assert.That(Blue(0, 0.25f, clamp: false), Is.EqualTo(0.5f).Within(1e-5), "half of the other edge");
        Assert.That(Blue(1, 1, clamp: false, linear: false), Is.Zero);
    }
}
