using System.Numerics;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>View distance scaling for EffectSkipTable, name tags, HP bars, and shadows on both KMS and GMS2 data.</summary>
[DataFixture]
public class ViewDistanceTests
{
    [TestCase("100", 100, true)]
    [TestCase("default", 100, true)]
    [TestCase("200%", 200, true)]
    [TestCase("max", 0, true)]
    [TestCase("unlimited", 0, true)]
    [TestCase("0", 0, true)]
    [TestCase("50", 100, false)]
    [TestCase("bad", 100, false)]
    public void ParsesViewDistanceText(string text, int want, bool known)
    {
        Assert.That(ViewDistanceOptions.Parse(text, out bool ok), Is.EqualTo(want));
        Assert.That(ok, Is.EqualTo(known));
    }

    [Test]
    public void Default100MatchesOriginalOverlaysAndShadowsBitForBit()
    {
        Assert.That(ViewDistanceOptions.ScaleOverlayDistance(1500f, 100), Is.EqualTo(1500f));
        Assert.That(ViewDistanceOptions.ScaleShadowDistance(4000f, 100), Is.EqualTo(4000f));
        Assert.That(ViewDistanceOptions.NameTagAlpha(700f, 700f, 1500f, 100), Is.EqualTo(1f));
        Assert.That(ViewDistanceOptions.NameTagAlpha(1500f, 700f, 1500f, 100), Is.EqualTo(0.4f).Within(1e-5f));

        // 200% doubles overlay and shadow distance
        Assert.That(ViewDistanceOptions.ScaleOverlayDistance(1500f, 200), Is.EqualTo(3000f));
        Assert.That(ViewDistanceOptions.ScaleShadowDistance(4000f, 200), Is.EqualTo(8000f));
        Assert.That(ViewDistanceOptions.NameTagAlpha(1400f, 700f, 1500f, 200), Is.EqualTo(1f));
        Assert.That(ViewDistanceOptions.NameTagAlpha(3000f, 700f, 1500f, 200), Is.EqualTo(0.4f).Within(1e-5f));

        // Max (0) disables overlay culling and caps shadow scale at 2.5x
        Assert.That(float.IsPositiveInfinity(ViewDistanceOptions.ScaleOverlayDistance(1500f, 0)), Is.True);
        Assert.That(ViewDistanceOptions.ScaleShadowDistance(4000f, 0), Is.EqualTo(10000f));
        Assert.That(ViewDistanceOptions.NameTagAlpha(50000f, 700f, 1500f, 0), Is.EqualTo(1f));
    }

    [Test]
    [GameData]
    public void EffectSkipTableScalesAllShippedDistancesAndUnlimitedSkipsNothing()
    {
        var packs = new PackSet(DataSets.Dir());
        string xml = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/effectoption.xml"));
        var t = EffectSkipTable.Parse(xml, 1);
        float baseNifPc = t.ViewDistance(EffectSkipTable.RowNif, 3);
        Assert.That(baseNifPc, Is.GreaterThan(0f));

        var eye = Vector3.Zero;
        var justPastBase = new Vector3(baseNifPc + 50f, 0, 0);
        var farAway = new Vector3(baseNifPc * 10f, 0, 0);

        // Default 1.0x: skipped past baseNifPc
        t.DistanceScale = ViewDistanceOptions.EffectDistanceScale(100);
        Assert.That(t.IsOutOfView(EffectSkipTable.RowNif, 3, justPastBase, eye), Is.True);

        // 200%: drawn past baseNifPc, still skipped past 2x
        t.DistanceScale = ViewDistanceOptions.EffectDistanceScale(200);
        Assert.That(t.IsOutOfView(EffectSkipTable.RowNif, 3, justPastBase, eye), Is.False);
        Assert.That(t.IsOutOfView(EffectSkipTable.RowNif, 3, new Vector3(baseNifPc * 2f + 50f, 0, 0), eye), Is.True);

        // Max (Unlimited): never skipped by distance
        t.DistanceScale = ViewDistanceOptions.EffectDistanceScale(0);
        Assert.That(t.IsOutOfView(EffectSkipTable.RowNif, 3, farAway, eye), Is.False);
    }
}
