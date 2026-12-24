using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// G15 — item customize HR/FD/CP (D10): the model head and the character creation reader both take the per-slot
/// flags through ItemCustomizeModel.Flags, asserted here on its fixture: GMS2 itempreset/1/02/10200001.xml &lt;customize&gt; holds the
/// flags as CHILDREN — HR scale="1" pony="0", FD translation/rotation/scale="0", CP xrotation/yrotation/zrotation/scale
/// ="0" with a &lt;transform&gt; preset — and the slot's one &lt;scale value="0.2,0.4,0.6,0.8,1"&gt;. KMS itemmodel/102.xml
/// 10200001 keeps customize@scale="1".
/// </summary>
[DataFixture]
public class RcG15ItemCustomizeTests
{
    /// <summary>The model row: a preset file of its own in GMS2, a row of itemmodel/NNN.xml in KMS.</summary>
    static XElement Model(PackSet packs, int preset) =>
        (PerFileTable.ItemModels(packs, preset / 100000) ?? GameStrings.Parse(packs.Read("Xml", $"itemmodel/{preset / 100000}.xml")))
            .Root.Elements("ItemModel")
            .FirstOrDefault(e => (string)e.Attribute("id") == preset.ToString());

    [Test]
    [GameData("kms")]
    public void TheKmsModelKeepsItsCustomizeScaleAttribute()
    {
        using var packs = new PackSet(RcGap.KmsData());
        var doc = GameStrings.Parse(packs.Read("Xml", "itemmodel/102.xml"));
        var cust = doc.Root.Elements("ItemModel").First(e => (string)e.Attribute("id") == "10200001").Element("customize");
        Assert.That(cust, Is.Not.Null);
        Assert.That((string)cust.Attribute("scale"), Is.EqualTo("1"));
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2PresetCarriesTheChildCustomizeFlags()
    {
        using var packs = new PackSet(DataSets.Dir());
        var model = Model(packs, 10200001);
        Assert.That(model, Is.Not.Null, "gms/itempreset/1/02/10200001.xml");
        var cust = model.Element("customize");
        Assert.That(cust, Is.Not.Null);
        var hr = cust.Element("HR");
        Assert.That((string)hr?.Attribute("scale"), Is.EqualTo("1"), "hair can change size");
        Assert.That((string)hr?.Attribute("pony"), Is.EqualTo("0"));
        var fd = cust.Element("FD");
        Assert.That(((string)fd?.Attribute("translation"), (string)fd?.Attribute("rotation"), (string)fd?.Attribute("scale")),
            Is.EqualTo(("0", "0", "0")));
        var cp = cust.Element("CP");
        Assert.That(((string)cp?.Attribute("xrotation"), (string)cp?.Attribute("yrotation"), (string)cp?.Attribute("zrotation"), (string)cp?.Attribute("scale")),
            Is.EqualTo(("0", "0", "0", "0")));
        Assert.That(ItemCustomizeModel.Flags(cust, ItemCustomizeModel.Kind.Hair), Is.EqualTo((true, false, false)), "the shared reader takes the HR child");
        Assert.That(ItemCustomizeModel.Flags(cust, ItemCustomizeModel.Kind.Decal), Is.EqualTo((false, false, false)));
        Assert.That(ItemCustomizeModel.Flags(cust, ItemCustomizeModel.Kind.Cap), Is.EqualTo((false, false, false)));
        var scale = model.Element("slots")?.Elements("slot").First(s => (string)s.Attribute("name") == "HR")?.Element("scale");
        Assert.That((string)scale?.Attribute("value"), Is.EqualTo("0.200000,0.400000,0.600000,0.800000,1.000000"));
    }

    /// <summary>The turn limits (userrotation min and max) and the hair attach flag of the hats, both data sets.</summary>
    [Test]
    [GameData]
    public void TheHatsCarryTheirTurnLimitsAndAttachFlag()
    {
        using var packs = new PackSet(DataSets.Dir());
        var turn = ItemCustomizeModel.Read(Model(packs, 11300002));
        Assert.That((turn.Type, turn.Rotation, turn.CapAttach), Is.EqualTo((ItemCustomizeModel.Kind.Cap, true, false)));
        Assert.That(turn.TurnMin, Is.EqualTo(new System.Numerics.Vector3(-15, -15, -180)));
        Assert.That(turn.TurnMax, Is.EqualTo(new System.Numerics.Vector3(15, 15, 180)));
        var hair = ItemCustomizeModel.Read(Model(packs, 11300000));
        Assert.That((hair.Rotation, hair.CapAttach), Is.EqualTo((true, true)));
        Assert.That((hair.TurnMin, hair.TurnMax), Is.EqualTo((new System.Numerics.Vector3(0, 0, -180), new System.Numerics.Vector3(0, 0, 180))));
        var plain = ItemCustomizeModel.Read(Model(packs, 10200001));
        Assert.That((plain.CapAttach, plain.TurnMin, plain.TurnMax), Is.EqualTo((false, default(System.Numerics.Vector3), default(System.Numerics.Vector3))));
    }
}
