using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A nif effect part's effectObjectKfmName (CNifEffectParam::m_strEffectObjectKfm, nifeffectparam.cpp:373): the kfm actor
/// the part makes as an effect object on the target's actor (CNifEffect::vfunc_4, nifeffectparam.cpp:685-691).</summary>
[DataFixture]
public class EffectObjectKfmTests
{
    [Test]
    public void ANifPartKeepsItsEffectObjectKfm()
    {
        var parts = EffectTable.Parse(System.Xml.Linq.XDocument.Parse(
            "<ms2><effect type=\"nif\" filePath=\"a.nif\" effectObjectKfmName=\" b.kfm \"/><effect type=\"nif\" filePath=\"c.nif\"/></ms2>"));
        Assert.That(parts.Select(p => p.EffectObjectKfm), Is.EqualTo(new[] { "b.kfm", "" }));
    }

    [Test, GameData]
    public void TheEffectXmlsThatNameAKfmObjectAreTheOnesTheClientHas()
    {
        using var packs = new PackSet(DataSets.Dir());
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        int xmls = 0;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            xmls++;
            foreach (var p in list.Where(p => p.EffectObjectKfm.Length > 0)) found[entry] = p.EffectObjectKfm;
        }
        TestContext.Out.WriteLine($"{xmls} effect xmls; with an effectObjectKfmName: " + string.Join(" | ", found.Select(kv => $"{kv.Key} -> {kv.Value}")));
        Assert.That(found, Is.Not.Empty, "the data names a kfm effect object");
        // the later GMS2 build (Steam depot) has a second keep effect, the leadskill one, that names the same kfm object
        Assert.That(found.Keys, Does.Contain("effect/ch/skill/soulbinder/eff_soulbinder_visiontorrent_keep_02.xml"), "the effect (a keep effect of a buff) that makes a kfm effect object");
        Assert.That(found.Keys, Is.SubsetOf(new[] { "effect/ch/skill/soulbinder/eff_soulbinder_visiontorrent_keep_02.xml", "effect/ch/leadskill/eff_soulbinder_keep_01.xml" }));
        Assert.That(found.Values.Distinct(), Is.EqualTo(new[] { "11001560_M_Vision" }), "the one kfm object they name");
    }
}
