using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Scale-invariant label and shadow metrics across uniform zoom steps (<see cref="TextRescale"/>): within one glyph-cache
/// ramp step, uniform scaling keeps the exact same label scale, shadow distance factor and quantized shadow blur key, with
/// zero floating-point drift and zero managed allocation.
/// </summary>
public class TextRescaleTests
{
    static readonly int[] FontSizeRamp = { 0, 0, 2, 4, 6, 8, 12, 16, 18, 22, 26, 32, 36, 40, 45, 50, 56, 64, 72, 80, 90, 108, 128, 147, 168, 194, 222, 256 };

    static int RampSize(float screenSize)
    {
        int size = (int)Math.Floor(screenSize);
        size += (size + 3) >> 2;
        if (size > 255) return 255;
        foreach (int step in FontSizeRamp) if (step >= size) return Math.Max(1, step);
        return 255;
    }

    static int ShadowRampSize(float screenSize)
    {
        int size = (int)Math.Floor(screenSize);
        if (size > 255) return 255;
        foreach (int step in FontSizeRamp) if (step >= size) return Math.Max(1, step);
        return 255;
    }

    [Test]
    public void UniformZoomStepsWithinOneRampHaveBitIdenticalLabelScaleAndShadowOffset()
    {
        // World map tile labels (13/14/15/18 px) under 720p (stage scale 2/3) and 1080p (stage scale 1) across all 11 zoom steps
        foreach (float stageScale in new[] { 2f / 3f, 1f, 1.5f })
            foreach (float size in new[] { 13f, 14f, 15f, 18f })
            {
                var seenLabelScale = new Dictionary<int, (float X, float Y)>();
                var seenShadowDist = new Dictionary<int, float>();
                var seenShadowBlur = new Dictionary<int, float>();
                for (int step = 0; step <= WorldMapZoom.Steps; step++)
                {
                    float s = stageScale * (float)WorldMapZoom.ScaleAt(step);
                    float screen = size * s;
                    int ramp = RampSize(screen);
                    float rasterScale = screen / ramp;
                    var ls = TextRescale.LabelScale(size, ramp, s, s, readable: false, rasterScale);
                    float sd = TextRescale.ShadowDistanceFactor(size, ramp, ramp, readable: false, s, s, rasterScale);
                    int sramp = ShadowRampSize(screen);
                    float sb = TextRescale.ShadowBlurKey(4f * s, sramp, screen);

                    if (seenLabelScale.TryGetValue(ramp, out var prevLs))
                        Assert.That(ls, Is.EqualTo(prevLs), $"size={size} stage={stageScale} step={step} ramp={ramp}");
                    else seenLabelScale[ramp] = ls;

                    if (seenShadowDist.TryGetValue(ramp, out var prevSd))
                        Assert.That(sd, Is.EqualTo(prevSd), $"shadow dist size={size} stage={stageScale} step={step} ramp={ramp}");
                    else seenShadowDist[ramp] = sd;

                    if (seenShadowBlur.TryGetValue(sramp, out var prevSb))
                        Assert.That(sb, Is.EqualTo(prevSb), $"shadow blur size={size} stage={stageScale} step={step} sramp={sramp}");
                    else seenShadowBlur[sramp] = sb;
                }
            }
    }

    [Test]
    public void NonUniformAndReadableScalesMatchDirectFormula()
    {
        float size = 14f, sx = 0.7f, sy = 0.9f;
        int ramp = RampSize(size * sy);
        float raster = size * sy / ramp;
        var (lx, ly) = TextRescale.LabelScale(size, ramp, sx, sy, readable: false, raster);
        Assert.That(lx, Is.EqualTo(raster / sx).Within(1e-6f));
        Assert.That(ly, Is.EqualTo(raster / sy).Within(1e-6f));

        var (rx, ry) = TextRescale.LabelScale(size, 12f, sx, sy, readable: true, raster);
        Assert.That(rx, Is.EqualTo(raster / sx));
        Assert.That(ry, Is.EqualTo(raster / sy));

        Assert.That(TextRescale.ShadowDistanceFactor(size, 10, 12, readable: false, sy, sy, raster), Is.EqualTo(sy / raster));
        Assert.That(TextRescale.ShadowDistanceFactor(size, 12, 12, readable: true, sy, sy, raster), Is.EqualTo(sy / raster));
    }

    [Test]
    public void ParentFilterScaleDifferentFromScreenScaleUsesDirectRatio()
    {
        // Parent clip filter at scale=1.0 forwarded onto a descendant TextNode inside a 0.5-scaled child clip (screenScale=0.5)
        float size = 14f, parentScale = 1.0f, screenScale = 0.5f;
        int ramp = RampSize(size * screenScale);
        float raster = size * screenScale / ramp;
        float got = TextRescale.ShadowDistanceFactor(size, ramp, ramp, readable: false, parentScale, screenScale, raster);
        Assert.That(got, Is.EqualTo(parentScale / raster));
        Assert.That(got, Is.Not.EqualTo(ramp / size));
    }

    [Test]
    public void RescaleHelpersAllocateNothing()
    {
        float acc = 0;
        for (int i = 0; i < 100; i++)
        {
            float s = (float)WorldMapZoom.ScaleAt(i % (WorldMapZoom.Steps + 1));
            var (x, y) = TextRescale.LabelScale(14f, 12f, s, s, false, 14f * s / 12f);
            acc += x + y + TextRescale.ShadowDistanceFactor(14f, 12, 12, false, s, s, 14f * s / 12f)
                   + TextRescale.ShadowBlurKey(4f * s, 8, 14f * s);
        }
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                float s = (float)WorldMapZoom.ScaleAt(i % (WorldMapZoom.Steps + 1));
                var (x, y) = TextRescale.LabelScale(14f, 12f, s, s, false, 14f * s / 12f);
                acc += x + y + TextRescale.ShadowDistanceFactor(14f, 12, 12, false, s, s, 14f * s / 12f)
                       + TextRescale.ShadowBlurKey(4f * s, 8, 14f * s);
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - b0);
        }
        Assert.That(acc, Is.GreaterThan(0));
        Assert.That(least, Is.Zero);
    }
}
