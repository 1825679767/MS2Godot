using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The skill files are read once for the skill table, the cast motions' rows and the attacks' damage table: the damage table
/// is given the skill table's elements (SkillDamageTable.AddOne), and a GMS2 per-skill file is parsed once
/// (PerSkillFile.Document) instead of parsed, written back, wrapped and parsed again. Both give what the text route gives.
/// </summary>
[DataFixture]
public class SkillReadOnceTests
{
    static readonly string[] Shapes =
    {
        "<ms2><basic><kinds/></basic><level value=\"1\"><motion><motionProperty sequenceName=\"a\" /><attack point=\"p\"><damageProperty rate=\"2\" /></attack></motion></level></ms2>",
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!-- c --><ms2 id=\"7\" k=\"v\"><basic/><level value=\"1\"><magicControl enable=\"1\"/></level></ms2>",
        "<ms2 a=\"1\" id='9' b=\"x &amp; y\"><basic/></ms2>",
        "<ms2/>",
        "<ms2></ms2>",
        "<other><level/></other>",
        "<ms2><basic></ms2>",
    };

    static XDocument TextRoute(string entry, string xml) => XDocument.Parse(PerSkillFile.Wrap(entry, xml));

    [Test]
    public void TheDocumentIsTheTextRoutesDocument()
    {
        foreach (var xml in Shapes)
        {
            XDocument want = null; Exception wantError = null;
            try { want = TextRoute("skill/10/10000001.xml", xml); } catch (Exception e) { wantError = e; }
            XDocument got = null; Exception gotError = null;
            try { got = PerSkillFile.Document("skill/10/10000001.xml", () => new StringReader(xml), () => xml); } catch (Exception e) { gotError = e; }
            if (wantError != null) { Assert.That(gotError, Is.Not.Null, xml); continue; }
            Assert.That(gotError, Is.Null, xml);
            Assert.That(XNode.DeepEquals(want.Root, got.Root), Is.True, xml + "\nwant " + want + "\ngot " + got);
        }
        var plain = PerSkillFile.Document("skilldata/000.xml", () => new StringReader("<ms2><skill id=\"1\"/></ms2>"), () => throw new AssertionException("no text read"));
        Assert.That((string)plain.Root.Element("skill").Attribute("id"), Is.EqualTo("1"), "a skilldata file is parsed as it is");
    }

    static void Same(SkillDamageTable want, SkillDamageTable got)
    {
        var eq = new SkillAttackDamage.Shared();
        Assert.That(got.SkillIds.OrderBy(i => i), Is.EqualTo(want.SkillIds.OrderBy(i => i)));
        int attacks = 0;
        foreach (uint id in want.SkillIds)
            for (int l = 0; l <= ushort.MaxValue; l++)
            {
                if (!want.HasLevel((int)id, l)) { if (l > 64) break; continue; }
                Assert.That(got.HasLevel((int)id, l), Is.True, $"{id} level {l}");
                for (int m = 0; m < 32; m++)
                    for (int a = 0; ; a++)
                    {
                        var w = want.Get((int)id, l, m, a); var g = got.Get((int)id, l, m, a);
                        if (w == null) { Assert.That(g, Is.Null, $"{id} {l} {m} {a}"); break; }
                        Assert.That(g != null && eq.Equals(w, g), Is.True, $"{id} {l} {m} {a}");
                        attacks++;
                    }
            }
        TestContext.Progress.WriteLine($"same damage rows: {want.SkillIds.Count()} skills, {attacks} attacks");
    }

    [Test]
    [GameData]
    public void TheSkillReadFeedsTheDamageTable()
    {
        using var packs = new PackSet(DataSets.Dir());
        var own = new GameTables(packs, "en").SkillDamage;
        own.Load();
        var g = new GameTables(packs, "en");
        g.Skills.Skills.Load();
        long before = GC.GetAllocatedBytesForCurrentThread();
        g.SkillDamage.Load();
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        // the old shape read every skill file again here: 11 MB on KMS, 3.3 GB on GMS2
        Assert.That(alloc, Is.LessThan(1 << 20), "the damage table was read by the skill read");
        Same(own, g.SkillDamage);
    }

    [Test]
    [GameData("gms2")]
    public void EveryPerSkillFileParsesAsTheTextRoute()
    {
        using var packs = new PackSet(DataSets.Dir());
        var files = GameTables.SkillFiles(packs);
        Assert.That(files.Count, Is.GreaterThan(9000));
        foreach (var f in files)
        {
            string text = Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", f));
            var got = PerSkillFile.Document(f, () => Ms2.Formats.Text.PackXml.Reader(packs.OpenRead("Xml", f)), () => text);
            Assert.That(XNode.DeepEquals(TextRoute(f, text).Root, got.Root), Is.True, f);
        }
    }
}
