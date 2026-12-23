using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The clock of the monochrome, radialBlur, gaussianBlur and postShimmer effects (<see cref="PostEffectClock"/>,
/// CScreenEffectBase and each kind's vfunc_7) on rows of the data, and every row of both data sets from start to end.</summary>
[DataFixture]
public class PostEffectClockTests
{
    static PostEffectClock Clock(string attrs) =>
        new(EffectTable.Parse(XDocument.Parse("<ms2><effects><effect " + attrs + "/></effects></ms2>"))[0].Post);

    [Test]
    public void ARainMapsMonochromeHasItsValueFromTheFirstFrameAndGoesAtOnce()
    {
        var m = Clock("type=\"monochrome\" saturationMax=\"0.8\" loop=\"true\"");
        m.Start(5);
        Assert.That(m.Tick(5), Is.True);
        Assert.That(m.Value, Is.EqualTo(0.8f).Within(1e-5), "no fade: no grey first frame");
        Assert.That(m.Tick(500), Is.True);
        Assert.That(m.Value, Is.EqualTo(0.8f).Within(1e-5));
        m.RequestEnd(500);
        Assert.That((m.Tick(500.01), m.Active), Is.EqualTo((false, false)));
    }

    [Test]
    public void AnOverGreyFadeStartsAtFullColour()
    {
        // the dark boss form: saturation 1 to -0.1 over 0.7 s, held, no fade end
        var m = Clock("type=\"monochrome\" saturationMin=\"1.0\" saturationMax=\"-0.1\" loop=\"true\" useFade=\"true\" fadeStartDuration=\"0.7\" fadeEndDuration=\"0\"");
        m.Start(0);
        m.Tick(0);
        Assert.That(m.Value, Is.EqualTo(1f).Within(1e-4), "the first frame is the unchanged picture");
        m.Tick(0.35);
        Assert.That(m.Value, Is.EqualTo(0.45f).Within(1e-3));
        m.Tick(60);
        Assert.That(m.Value, Is.EqualTo(-0.1f).Within(1e-4));
        m.RequestEnd(60);
        Assert.That(m.Tick(60), Is.False, "no fade end: over at once");
    }

    [Test]
    public void AShimmerFadesOutFromItsStrengthToItsLeast()
    {
        var m = Clock("type=\"postShimmer\" blendingMin=\"0.2\" blendingMax=\"0.3\" loop=\"true\" useFade=\"true\" fadeStartDuration=\"1\" fadeEndDuration=\"0.5\"");
        m.Start(0);
        Assert.That(m.Value, Is.EqualTo(0f), "the start sets the strength to 0");
        m.Tick(0.5);
        Assert.That(m.Value, Is.EqualTo(0.25f).Within(1e-4));
        m.Tick(9);
        m.RequestEnd(9);
        m.Tick(9.25);
        Assert.That(m.Value, Is.EqualTo(0.25f).Within(1e-4));
        Assert.That(m.Tick(9.51), Is.False);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryRowReachesItsValueAndEnds(string env)
    {
        using var packs = new PackSet(RcGap.Data(env));
        var effects = new EffectTable(packs);
        int rows = 0;
        var bad = new List<string>();
        foreach (var entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("effect/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            if (effects.Get(entry["effect/".Length..]) is not { } parts) continue;
            foreach (var part in parts)
            {
                if (part.ScreenPass is not { } p) continue;
                rows++;
                var m = new PostEffectClock(p);
                float lo = Math.Min(p.EffectiveMin, p.EffectiveMax), hi = Math.Max(p.EffectiveMin, p.EffectiveMax);
                m.Start(100);
                bool full = false, over = false;
                double asked = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int f = 0; f < 60 * 20 && !over; f++)
                {
                    double t = 100 + f / 60.0;
                    if (p.Loop && asked == 0 && t > 106) m.RequestEnd(asked = t);
                    over = !m.Tick(t);
                    if (over) { if (asked > 0 && t - asked > p.FadeEnd + 0.05) bad.Add($"{entry}: {t - asked:F2} s to end"); break; }
                    if (MathF.Abs(m.Value - p.EffectiveMax) < 0.06f) full = true;
                    if (m.Value != 0f && (m.Value < lo - 1e-4f || m.Value > hi + 1e-4f)) { bad.Add($"{entry}: value {m.Value}"); break; }
                }
                if (GC.GetAllocatedBytesForCurrentThread() - before > 0 && bad.Count == 0) bad.Add($"{entry}: a frame allocates");
                if (!full) bad.Add($"{entry}: never at {p.EffectiveMax}");
                if (!over) bad.Add($"{entry}: still on");
            }
        }
        TestContext.Progress.WriteLine($"{env}: {rows} rows run");
        Assert.That(rows, Is.EqualTo(env == "MS2_DATA" ? 34 : 29));
        Assert.That(bad, Is.Empty);
    }
}
