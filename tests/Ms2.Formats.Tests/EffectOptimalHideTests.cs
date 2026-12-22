using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>CEffectParam::vfunc_7's first test (effectservice.cpp:245-259): a part without ignoreOptimize is refused for an owner
/// the optimizer hides (NoticeMessage::CanShow), a part with it is made.</summary>
[DataFixture]
public class EffectOptimalHideTests
{
    [Test]
    public void AHiddenOwnerRefusesThePartsWithoutIgnoreOptimize()
    {
        var parts = EffectTable.Parse(System.Xml.Linq.XDocument.Parse(
            "<ms2><effect type=\"nif\" filePath=\"a.nif\"/><effect type=\"nif\" filePath=\"b.nif\" ignoreOptimize=\"true\"/></ms2>"));
        Assert.That(parts.Select(p => p.IgnoreOptimize), Is.EqualTo(new[] { false, true }));

        var shown = EffectOwner.OfKind(3);
        var hidden = shown with { OptimalHidden = true };
        Assert.That(parts.Where(p => !p.SkippedFor(shown)).Select(p => p.FilePath), Is.EqualTo(new[] { "a.nif", "b.nif" }), "a shown owner gets both");
        Assert.That(parts.Where(p => !p.SkippedFor(hidden)).Select(p => p.FilePath), Is.EqualTo(new[] { "b.nif" }), "a hidden owner only the part that ignores the optimizer");
    }

    [Test, GameData]
    public void TheDataSetsHavePartsThatIgnoreTheOptimizer()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = EffectTable.For(packs);
        int xmls = 0, parts = 0, ignoring = 0, childOnly = 0;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            xmls++;
            parts += list.Count;
            ignoring += list.Count(p => p.IgnoreOptimize);
            // CEffectData::HasIgnoreOptimizeParam (effectservice.cpp:504) asks the file's own parts, not a random part's children
            bool own = list.Any(p => p.IgnoreOptimize && p.RandomParent < 0);
            if (!own && list.Any(p => p.IgnoreOptimize)) childOnly++;
            Assert.That(table.HasIgnoreOptimize(entry["effect/".Length..]), Is.EqualTo(own), entry);
        }
        Assert.That(table.HasIgnoreOptimize("no/such/file.xml"), Is.False);
        TestContext.Out.WriteLine($"files with ignoreOptimize only on a random part's child: {childOnly}");
        TestContext.Out.WriteLine($"ignoreOptimize: {ignoring} of {parts} parts in {xmls} effect xmls");
        Assert.That(ignoring, Is.GreaterThan(0), "some parts ignore the optimizer");
        Assert.That(ignoring, Is.LessThan(parts / 2), "most do not");
    }
}
