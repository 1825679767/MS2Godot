using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A light part's update bits (CLightEffectParam::vfunc_1 @0x141449600, lighteffectparam.cpp:218-231): each is false
/// unless its attribute says true, with or without the update element; other parts keep reading an absent one as true.</summary>
public class EffectLightUpdateTests
{
    static EffectPart Part(string type, string inner) =>
        EffectTable.Parse(XDocument.Parse($"<effects><effect type=\"{type}\" filePath=\"a.nif\">{inner}<light dimmer=\"1\"/></effect></effects>"))[0];

    /// <summary>usePreDataTransform (lighteffectparam.cpp:242, :329-337, :355): at a place, the translate is added as written; without
    /// it the light stands at the translate from the map's origin.</summary>
    [Test]
    public void OnlyALightWithUsePreDataTransformStandsAtThePlace()
    {
        var at = new Vec3(100, 200, 300);
        float[] translate = { 10, 0, 400 };
        var parts = new[] { "usePreDataTransform=\"true\"", "usePreDataTransform=\"false\"", "" }
            .Select(a => EffectTable.Parse(XDocument.Parse($"<effects><effect type=\"light\"><light {a}/></effect></effects>"))[0].Light).ToArray();
        Assert.That(parts.Select(l => l.UsePreDataTransform), Is.EqualTo(new[] { true, false, false }));
        Assert.That(parts.Select(l => l.PlaceAt(at, translate)), Is.EqualTo(new[] { new Vec3(110, 200, 700), new Vec3(10, 0, 400), new Vec3(10, 0, 400) }));
    }

    static (bool, bool, bool) Bits(EffectPart p) => (p.UpdateTranslate, p.UpdateRotation, p.UpdateScale);

    [Test]
    public void ALightReadsAnAbsentUpdateAttributeAsFalse()
    {
        Assert.That(Bits(Part("light", "<update translate=\"true\"/>")), Is.EqualTo((true, false, false)));
        Assert.That(Bits(Part("light", "<update rotation=\"true\" scale=\"true\"/>")), Is.EqualTo((false, true, true)));
        Assert.That(Bits(Part("light", "<update/>")), Is.EqualTo((false, false, false)));
        Assert.That(Bits(Part("light", "")), Is.EqualTo((false, false, false)), "no update element: none of the bits");
        Assert.That(Bits(Part("light", "<update translate=\"true\" rotation=\"true\" scale=\"true\"/>")), Is.EqualTo((true, true, true)));
    }

    [Test]
    public void OtherPartsKeepAnAbsentUpdateAttributeTrue()
    {
        Assert.That(Bits(Part("nif", "")), Is.EqualTo((true, true, true)));
        Assert.That(Bits(Part("nif", "<update translate=\"true\"/>")), Is.EqualTo((true, true, true)));
        Assert.That(Bits(Part("nif", "<update rotation=\"false\"/>")), Is.EqualTo((true, false, true)));
    }
}
