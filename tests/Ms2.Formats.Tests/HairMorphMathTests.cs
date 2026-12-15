using System.Xml.Linq;
using Ms2.Formats.Model;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>HairMorphMath: the mesh names CNifModel::vfunc_10 weights, the part scale GetPartScale returns for a hair
/// (CHairExtraData m_fScale, defaults then packet), and the positions a weight draws.</summary>
public class HairMorphMathTests
{
    static XElement Slot(params string[] scales) =>
        new("slot", new XAttribute("name", "HR"), scales.Select(s => new XElement("scale", new XAttribute("value", s))));

    static readonly XElement Scaled = new("customize", new XAttribute("scale", "1"));
    static readonly XElement Gms2Scaled = new("customize", new XElement("HR", new XAttribute("scale", "1")));

    static float[] App(float s0, float s1)
    {
        var a = new float[14];
        a[0] = s0;
        a[7] = s1;
        return a;
    }

    [Test]
    public void TheThreeNamesTakeTheirPartScale()
    {
        Assert.That(HairMorphMath.PartOf("HR:0"), Is.EqualTo(0));
        Assert.That(HairMorphMath.PartOf("HR0:0"), Is.EqualTo(0));
        Assert.That(HairMorphMath.PartOf("HR1:1"), Is.EqualTo(1));
        foreach (var n in new[] { "HR:1", "HR1:0", "HR", "hr:0", "Editable Mesh", "", null })
            Assert.That(HairMorphMath.PartOf(n), Is.EqualTo(-1), n ?? "null");
    }

    [Test]
    public void PartScaleIsThePacketScaleOfEachPart()
    {
        var slot = Slot("0.5", "0.5");
        foreach (var cust in new[] { Scaled, Gms2Scaled })
        {
            Assert.That(HairMorphMath.PartScale(slot, cust, App(0.25f, 0.75f), 0), Is.EqualTo(0.25f));
            Assert.That(HairMorphMath.PartScale(slot, cust, App(0.25f, 0.75f), 1), Is.EqualTo(0.75f));
            Assert.That(HairMorphMath.PartScale(slot, cust, App(1f, 0f), 0), Is.EqualTo(1f));
            Assert.That(HairMorphMath.PartScale(slot, cust, App(-0.5f, 2f), 0), Is.EqualTo(0f), "ClampScales: a negative scale is 0");
            Assert.That(HairMorphMath.PartScale(slot, cust, App(-0.5f, 2f), 1), Is.EqualTo(2f), "no upper clamp");
        }
    }

    [Test]
    public void WithoutPacketScaleTheItemDefaultsHold()
    {
        var slot = Slot("0.1,0.2,0.3", "0.9");
        // the customize does not set scale (m_bUseScale 0): the packet scale is not read
        Assert.That(HairMorphMath.PartScale(slot, new XElement("customize"), App(0.7f, 0.7f), 0), Is.EqualTo(0.1f));
        Assert.That(HairMorphMath.PartScale(slot, null, App(0.7f, 0.7f), 1), Is.EqualTo(0.9f));
        // the pick names the list value (rand() % count), per part
        var pick = new HairPlacement.Pick(0, 4, 7);
        Assert.That(HairMorphMath.PartScale(slot, null, null, 0, pick), Is.EqualTo(0.2f));
        Assert.That(HairMorphMath.PartScale(slot, null, null, 1, pick), Is.EqualTo(0.9f));
        // a short packet (no hair data) or a NaN float keeps the defaults even when scale is set
        Assert.That(HairMorphMath.PartScale(slot, Scaled, Array.Empty<float>(), 0), Is.EqualTo(0.1f));
        var nan = App(0.7f, 0.7f);
        nan[3] = float.NaN;
        Assert.That(HairMorphMath.PartScale(slot, Scaled, nan, 0), Is.EqualTo(0.1f), "vfunc_6 returns before any write");
        // no list for the part: GetRandomValue of an empty list is 1
        Assert.That(HairMorphMath.PartScale(Slot("0.4"), Scaled, null, 1), Is.EqualTo(1f));
        Assert.That(HairMorphMath.PartScale(null, null, null, 0), Is.EqualTo(1f));
    }

    [Test]
    public void TheWeightDrawsBasePlusWeightTimesTheTarget()
    {
        var morph = new MorphAnim { Base = new[] { 0f, 1f, 2f, 3f, 4f, 5f }, Deltas = new[] { new[] { 1f, 0f, -2f, 0.5f, 0f, 10f } } };
        Assert.That(HairMorphMath.MorphedPositions(morph, 0f), Is.EqualTo(morph.Base));
        Assert.That(HairMorphMath.MorphedPositions(morph, 0.5f), Is.EqualTo(new[] { 0.5f, 1f, 1f, 3.25f, 4f, 10f }));
        Assert.That(HairMorphMath.MorphedPositions(morph, 1f), Is.EqualTo(new[] { 1f, 1f, 0f, 3.5f, 4f, 15f }));
        Assert.That(HairMorphMath.MorphedPositions(morph, 0.0005f), Is.EqualTo(morph.Base), "a weight under 0.001 is skipped");
        Assert.That(morph.Base, Is.EqualTo(new[] { 0f, 1f, 2f, 3f, 4f, 5f }), "the base is not written");
    }
}
