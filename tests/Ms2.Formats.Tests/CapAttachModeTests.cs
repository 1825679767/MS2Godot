using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The attach mode of a cap (CEquipment::FUN_1411e5c10): 0 its free place, 1 the ray fit to the hair, the rest the hair's transform.</summary>
[DataFixture]
public class CapAttachModeTests
{
    [TestCase("<customize/>", 0)]
    [TestCase("<customize capAttach='0'/>", 0)]
    [TestCase("<customize capAttach='1'/>", 1)]
    [TestCase("<customize><CP/></customize>", 0)]
    [TestCase("<customize><CP attach='0'/></customize>", 0)]
    [TestCase("<customize><CP attach='1'/></customize>", 1)]
    [TestCase("<customize><CP attach='2'/></customize>", 2)]
    [TestCase("<customize><CP attach=''/></customize>", 0)]
    public void TheModeIsTheAttachNumber(string xml, int mode)
    {
        Assert.That(CapPlacementMath.AttachMode(XElement.Parse(xml)), Is.EqualTo(mode));
        Assert.That(CapPlacementMath.AttachMode(null), Is.Zero);
    }

    [Test]
    [GameData]
    public void TheModesOfTheDataSetsCaps()
    {
        var packs = PackSet.Shared(DataSets.Dir());
        var modes = new SortedDictionary<int, int>();
        var forms = new SortedDictionary<string, int>();
        foreach (var name in packs.List("Xml").Where(n => n.StartsWith("itemmodel/") || n.StartsWith("itempreset/")))
        {
            XDocument d;
            try { d = PackXml.Parse(packs.Read("Xml", name)); } catch (System.Xml.XmlException) { continue; }
            foreach (var c in d.Descendants("customize"))
            {
                int mode = CapPlacementMath.AttachMode(c);
                modes[mode] = modes.GetValueOrDefault(mode) + 1;
                string form = $"capAttach={(string)c.Attribute("capAttach") ?? "-"} CP@attach={(string)c.Element("CP")?.Attribute("attach") ?? "-"}";
                forms[form] = forms.GetValueOrDefault(form) + 1;
            }
        }
        TestContext.Out.WriteLine($"ATTACH {DataSets.Name}: {string.Join(", ", modes.Select(m => $"{m.Key}: {m.Value}"))} | {string.Join("; ", forms.Select(f => $"{f.Key}: {f.Value}"))}");
        Assert.That(modes.Keys, Is.SubsetOf(new[] { 0, 1 }), "no cap uses another mode");
        Assert.That(modes.GetValueOrDefault(1), Is.Positive);
    }
}
