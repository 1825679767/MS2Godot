using System;
using System.IO;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Opt-in HDR display output policy, slider clamping/parsing, headroom fallback and highlight shoulder math
/// (<see cref="HdrDisplay"/>). Pure C#, runs in Debug and Release without a display.
/// </summary>
public class HdrDisplayTests
{
    [Test]
    public void DefaultsAndBoundsAreSane()
    {
        Assert.That(HdrDisplay.DefaultPeakNits, Is.InRange(HdrDisplay.PeakMinNits, HdrDisplay.PeakMaxNits));
        Assert.That(HdrDisplay.DefaultPaperWhiteNits, Is.InRange(HdrDisplay.PaperWhiteMinNits, HdrDisplay.PaperWhiteMaxNits));
        Assert.That(HdrDisplay.DefaultPeakNits, Is.GreaterThan(HdrDisplay.DefaultPaperWhiteNits));

        Assert.That(HdrDisplay.ClampPeak(50f), Is.EqualTo(HdrDisplay.PeakMinNits));
        Assert.That(HdrDisplay.ClampPeak(5000f), Is.EqualTo(HdrDisplay.PeakMaxNits));
        Assert.That(HdrDisplay.ClampPeak(float.NaN), Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(HdrDisplay.ClampPeak(float.PositiveInfinity), Is.EqualTo(HdrDisplay.DefaultPeakNits));

        Assert.That(HdrDisplay.ClampPaperWhite(10f), Is.EqualTo(HdrDisplay.PaperWhiteMinNits));
        Assert.That(HdrDisplay.ClampPaperWhite(900f), Is.EqualTo(HdrDisplay.PaperWhiteMaxNits));
        Assert.That(HdrDisplay.ClampPaperWhite(float.NaN), Is.EqualTo(HdrDisplay.DefaultPaperWhiteNits));
    }

    [Test]
    public void ParseAcceptsValidAndRejectsOutOfRangeOrGarbage()
    {
        Assert.That(HdrDisplay.ParsePeak(null, out bool k0), Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(k0, Is.True);
        Assert.That(HdrDisplay.ParsePeak("1200", out bool k1), Is.EqualTo(1200f));
        Assert.That(k1, Is.True);
        Assert.That(HdrDisplay.ParsePeak("9999", out bool k2), Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(k2, Is.False);
        Assert.That(HdrDisplay.ParsePeak("bright", out bool k3), Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(k3, Is.False);

        Assert.That(HdrDisplay.ParsePaperWhite("", out bool p0), Is.EqualTo(HdrDisplay.DefaultPaperWhiteNits));
        Assert.That(p0, Is.True);
        Assert.That(HdrDisplay.ParsePaperWhite("250", out bool p1), Is.EqualTo(250f));
        Assert.That(p1, Is.True);
        Assert.That(HdrDisplay.ParsePaperWhite("50", out bool p2), Is.EqualTo(HdrDisplay.DefaultPaperWhiteNits));
        Assert.That(p2, Is.False);
    }

    [Test]
    public void SnapRoundsToSliderStepWithinBounds()
    {
        Assert.That(HdrDisplay.Snap(1024f, HdrDisplay.PeakMinNits, HdrDisplay.PeakMaxNits, HdrDisplay.PeakStepNits, HdrDisplay.DefaultPeakNits), Is.EqualTo(1000f));
        Assert.That(HdrDisplay.Snap(1026f, HdrDisplay.PeakMinNits, HdrDisplay.PeakMaxNits, HdrDisplay.PeakStepNits, HdrDisplay.DefaultPeakNits), Is.EqualTo(1050f));
        Assert.That(HdrDisplay.Snap(194f, HdrDisplay.PaperWhiteMinNits, HdrDisplay.PaperWhiteMaxNits, HdrDisplay.PaperWhiteStepNits, HdrDisplay.DefaultPaperWhiteNits), Is.EqualTo(190f));
        Assert.That(HdrDisplay.Snap(196f, HdrDisplay.PaperWhiteMinNits, HdrDisplay.PaperWhiteMaxNits, HdrDisplay.PaperWhiteStepNits, HdrDisplay.DefaultPaperWhiteNits), Is.EqualTo(200f));
        Assert.That(HdrDisplay.Snap(float.NaN, 80f, 400f, 10f, 200f), Is.EqualTo(200f));
    }

    [Test]
    public void EffectiveHeadroomFallsBackToSdrWhenOffOrUnsupported()
    {
        // Off -> always 1.0 regardless of display HDR capability
        Assert.That(HdrDisplay.EffectiveHeadroom(false, true, 6f, 1000f, 200f), Is.EqualTo(1f));
        // On, but display reports no HDR (e.g. X11 or SDR monitor) -> 1.0 fallback
        Assert.That(HdrDisplay.EffectiveHeadroom(true, false, 6f, 1000f, 200f), Is.EqualTo(1f));
        Assert.That(HdrDisplay.EffectiveHeadroom(true, true, 1f, 1000f, 200f), Is.EqualTo(1f));
        Assert.That(HdrDisplay.EffectiveHeadroom(true, true, float.NaN, 1000f, 200f), Is.EqualTo(1f));
        // Peak <= paper white -> 1.0 (no negative headroom)
        Assert.That(HdrDisplay.EffectiveHeadroom(true, true, 6f, 200f, 250f), Is.EqualTo(1f));
    }

    [Test]
    public void EffectiveHeadroomRespectsUserRatioAndDisplayCeiling()
    {
        // Peak 1000 / paper white 200 = 5.0 within OS ceiling 6.0
        Assert.That(HdrDisplay.EffectiveHeadroom(true, true, 6f, 1000f, 200f), Is.EqualTo(5f).Within(1e-5f));
        // Clamped to OS display ceiling when display is dimmer than slider
        Assert.That(HdrDisplay.EffectiveHeadroom(true, true, 3.2f, 1000f, 200f), Is.EqualTo(3.2f).Within(1e-5f));
        // Brighter paper white lowers headroom ratio proportionally
        Assert.That(HdrDisplay.EffectiveHeadroom(true, true, 10f, 1000f, 400f), Is.EqualTo(2.5f).Within(1e-5f));
    }

    [Test]
    public void HighlightShoulderPreservesPaperWhiteAndExtendsHighlightsSmoothly()
    {
        const float maxLin = 5f;
        // Every SDR value in [0, 1] is bit-identical to SDR at paper white
        foreach (float g in new[] { 0f, 0.02f, 0.18f, 0.5f, 0.85f, 1f })
            Assert.That(HdrDisplay.FinishChannel(g, maxLin), Is.EqualTo(HdrDisplay.FinishChannel(g, 1f)), $"gamma {g}");

        // C1 continuity at linear 1.0: slope on the right equals 1.0
        const float eps = 1e-4f;
        float rightSlope = (HdrDisplay.ExtendHighlightLinear(1f + eps, maxLin) - 1f) / eps;
        Assert.That(rightSlope, Is.EqualTo(1f).Within(1e-3f), "C1 continuous at paper white");

        // Monotonic and bounded strictly below maxLin above 1.0
        float prev = 1f;
        foreach (float g in new[] { 1.1f, 1.4f, 2.0f, 3.0f, 6.0f, 20.0f })
        {
            float y = HdrDisplay.FinishChannel(g, maxLin);
            Assert.That(y, Is.GreaterThan(prev), $"monotonic at gamma {g}");
            Assert.That(y, Is.LessThan(maxLin), $"bounded below maxLin at gamma {g}");
            prev = y;
        }
        Assert.That(prev, Is.GreaterThan(4.5f), "approaches peak headroom for strong highlights");
    }

    [Test]
    public void HotPathAllocatesZeroBytes()
    {
        float acc = 0f;
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 4096; i++)
            {
                float h = HdrDisplay.EffectiveHeadroom(true, true, 5f, 1000f, 200f);
                acc += HdrDisplay.FinishChannel((i & 255) * 0.02f, h);
            }
        });
        Assert.That(acc, Is.GreaterThan(0f));
        Assert.That(alloc, Is.Zero);
    }

    [Test]
    public void Ms2BloomShaderHasSdrIdentityGuardAndHdrShoulder()
    {
        string root = "";
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "game", "scripts", "Ms2Bloom.cs"))) { root = d.FullName; break; }
        Assert.That(root, Is.Not.Empty);
        string src = File.ReadAllText(Path.Combine(root, "game", "scripts", "Ms2Bloom.cs"));
        Assert.That(src, Does.Contain("if (pc.hdr_max <= 1.0) return to_linear(g);"), "SDR path stays exact to_linear");
        Assert.That(src, Does.Contain("head * ex / (ex + vec3(head))"), "HDR C1 highlight shoulder");
    }
}
