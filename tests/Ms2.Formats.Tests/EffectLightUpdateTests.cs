using System.Xml.Linq;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A light part's update bits (CLightEffectParam::vfunc_1 @0x141449600, lighteffectparam.cpp:218-231): each is false
/// unless its attribute says true, with or without the update element; other parts keep reading an absent one as true.</summary>
public class EffectLightUpdateTests
{
    static EffectPart Part(string type, string inner) =>
        EffectTable.Parse(XDocument.Parse($"<effects><effect type=\"{type}\" filePath=\"a.nif\">{inner}<light dimmer=\"1\"/></effect></effects>"))[0];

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
