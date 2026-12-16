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
    public void ParseAcceptsValidClampsOutOfRangeAndRejectsGarbage()
    {
        Assert.That(HdrDisplay.ParsePeak(null, out bool k0), Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(k0, Is.True);
        Assert.That(HdrDisplay.ParsePeak("1200", out bool k1), Is.EqualTo(1200f));
        Assert.That(k1, Is.True);
        // Finite out-of-range values clamp to [min, max] with known=false so a warning is logged
        Assert.That(HdrDisplay.ParsePeak("9999", out bool k2), Is.EqualTo(HdrDisplay.PeakMaxNits));
        Assert.That(k2, Is.False);
        Assert.That(HdrDisplay.ParsePeak("50", out bool k2lo), Is.EqualTo(HdrDisplay.PeakMinNits));
        Assert.That(k2lo, Is.False);
        Assert.That(HdrDisplay.ParsePeak("bright", out bool k3), Is.EqualTo(HdrDisplay.DefaultPeakNits));
        Assert.That(k3, Is.False);

        Assert.That(HdrDisplay.ParsePaperWhite("", out bool p0), Is.EqualTo(HdrDisplay.DefaultPaperWhiteNits));
        Assert.That(p0, Is.True);
        Assert.That(HdrDisplay.ParsePaperWhite("250", out bool p1), Is.EqualTo(250f));
        Assert.That(p1, Is.True);
        Assert.That(HdrDisplay.ParsePaperWhite("50", out bool p2), Is.EqualTo(HdrDisplay.PaperWhiteMinNits));
        Assert.That(p2, Is.False);
        Assert.That(HdrDisplay.ParsePaperWhite("900", out bool p2hi), Is.EqualTo(HdrDisplay.PaperWhiteMaxNits));
        Assert.That(p2hi, Is.False);
    }

    [Test]
    public void ResolveStateKeepsHdr2DAlignedAndClampsWindowsPair()
    {
        // Off -> never requests HDR, Hdr2D stays false
        var off = HdrDisplay.ResolveState(false, true, true, true, 5f, 1000f, 200f);
        Assert.That(off.RequestHdrOutput, Is.False);
        Assert.That(off.Active, Is.False);
        Assert.That(off.MaxLinear, Is.EqualTo(1f));
        Assert.That(off.Hdr2D, Is.False);

        // gl_compatibility (no RenderingDevice) on Windows/Wayland -> never requests HDR, Hdr2D stays false
        var compat = HdrDisplay.ResolveState(true, false, true, false, 1f, 1000f, 200f);
        Assert.That(compat.RequestHdrOutput, Is.False);
        Assert.That(compat.Active, Is.False);
        Assert.That(compat.Hdr2D, Is.False);

        // X11 (display server lacks HDR) -> never requests HDR, Hdr2D stays false
        var x11 = HdrDisplay.ResolveState(true, true, false, false, 1f, 1000f, 200f);
        Assert.That(x11.RequestHdrOutput, Is.False);
        Assert.That(x11.Hdr2D, Is.False);

        // Windows/Wayland SDR monitor: RequestHdrOutput=true forces Godot 4.8 linear HDR 2D, so Hdr2D MUST be true!
        var sdrMon = HdrDisplay.ResolveState(true, true, true, false, 1f, 1000f, 200f);
        Assert.That(sdrMon.RequestHdrOutput, Is.True);
        Assert.That(sdrMon.Active, Is.False);
        Assert.That(sdrMon.MaxLinear, Is.EqualTo(1f));
        Assert.That(sdrMon.Hdr2D, Is.True);

        // HDR monitor with peak <= paperWhite: MaxLinear=1.0, Hdr2D MUST stay true, Windows peak clamped >= paperWhite
        var inv = HdrDisplay.ResolveState(true, true, true, true, 5f, 200f, 400f);
        Assert.That(inv.RequestHdrOutput, Is.True);
        Assert.That(inv.Active, Is.False);
        Assert.That(inv.MaxLinear, Is.EqualTo(1f));
        Assert.That(inv.Hdr2D, Is.True);
        Assert.That(inv.WindowsPeakNits, Is.EqualTo(400f));
        Assert.That(inv.WindowsPaperWhiteNits, Is.EqualTo(400f));

        // Active HDR monitor with 1000/200 nits
        var on = HdrDisplay.ResolveState(true, true, true, true, 6f, 1000f, 200f);
        Assert.That(on.RequestHdrOutput, Is.True);
        Assert.That(on.Active, Is.True);
        Assert.That(on.MaxLinear, Is.EqualTo(5f).Within(1e-5f));
        Assert.That(on.Hdr2D, Is.True);
        Assert.That(on.WindowsPeakNits, Is.EqualTo(1000f));
        Assert.That(on.WindowsPaperWhiteNits, Is.EqualTo(200f));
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
        Assert.That(src, Does.Contain("if (pc.traced > 0.5) return min(lin, vec3(pc.hdr_max));"), "PT skips double compression");
        Assert.That(src, Does.Contain("head * ex / (ex + vec3(head))"), "HDR C1 highlight shoulder");
        Assert.That(src, Does.Contain("vec3 sdr = min(mix(min(s, vec3(1.0)), oc, a), vec3(1.0));"), "outline keeps orange/green hue in HDR");
    }
}
