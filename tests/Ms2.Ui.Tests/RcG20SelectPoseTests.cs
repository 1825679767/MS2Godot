using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The data of the character select poses: GMS2 has no anikeyinfo/ (so the poses' effect keys are absent; Bore and BoreIdle
/// still play from the model's .kf) and its table/pcactiondata.xml keeps the same 24 CHARACTER_SELECT_BORE rows; the KMS
/// anikeyinfo/male.xml keeps its keys.
/// </summary>
[DataFixture]
public class RcG20SelectPoseTests
{
    [Test]
    [GameData("kms")]
    public void TheKmsAnikeyInfoKeepsItsBoreKeys()
    {
        using var packs = new PackSet(RcGap.KmsData());
        Assert.That(packs.Exists("Xml", "anikeyinfo/male.xml"), Is.True, "kms anikeyinfo/male.xml");
        var doc = GameStrings.Parse(packs.Read("Xml", "anikeyinfo/male.xml"));
        Assert.That(doc.Descendants("key").Any(k => ((string)k.Attribute("name") ?? "").Contains("Bore_A")), Is.True);
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2HasNoAnikeyInfoAndKeepsThePoseNames()
    {
        using var packs = new PackSet(DataSets.Dir());
        Assert.That(packs.Exists("Xml", "anikeyinfo/male.xml"), Is.False, "GMS2 has no anikeyinfo/");
        var doc = GameStrings.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        var bore = doc.Descendants("v").Count(v => ((string)v.Attribute("type") ?? "").StartsWith("CHARACTER_SELECT_BORE"));
        Assert.That(bore, Is.EqualTo(24), "12 CHARACTER_SELECT_BORE and 12 _IDLE rows, the same as KMS");
    }
}
