using System.Text;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The makeup decal of every item model of the data set (<see cref="CharacterDecal"/>, CharacterDecalData::Read @0x1401e4090):
/// each model with an FD slot first has a decal file, the file is in the textures archive, and its placements read; the
/// record's floats map to the DecalMapTransform the way ApplySkinDecal passes them (@0x1411e6b50, equipment.cpp:1745-1749),
/// and the decal UV is TexCoordTransform2D's (ms2materialnodelibrary.cpp:4133-4192).
/// </summary>
[DataFixture]
public class CharacterDecalTests
{
    /// <summary>Decal files the GMS2 presets name that its textures archive does not hold (a data gap: the client draws
    /// nothing for them either).</summary>
    static readonly HashSet<string> Gms2Missing = new(StringComparer.Ordinal)
    {
        "item_makeup/10400225_makeup008.dds", "item_makeup/10400227_makeup009.dds", "item_makeup/10400229_makeup010.dds",
        "item_makeup/10400231_makeup011.dds", "item_makeup/10400233_makeup012.dds", "item_makeup/10400235_makeup013.dds",
        "item_makeup/10400237_makeup014.dds",
    };

    /// <summary>Every &lt;ItemModel&gt; row of the data set that names an FD slot: the KMS itemmodel files, else the GMS2
    /// itempreset files (as PerFileTable gives them). The raw text is looked at first, so only rows that may hold one are parsed.</summary>
    static IEnumerable<XElement> FdRows(Ms2.Formats.Pack.PackSet packs)
    {
        var names = packs.List("Xml").OrderBy(n => n, StringComparer.Ordinal).ToList();
        var kms = names.Where(n => n.StartsWith("itemmodel/", StringComparison.OrdinalIgnoreCase)
                                   && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        if (kms.Count > 0)
        {
            foreach (var n in kms)
            {
                var bytes = packs.Read("Xml", n);
                if (!Encoding.UTF8.GetString(bytes).Contains("\"FD\"", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var e in GameStrings.Parse(bytes).Root?.Elements("ItemModel") ?? Enumerable.Empty<XElement>())
                    if (e.Element("slots")?.Elements("slot").Any(IsFd) == true) yield return e;
            }
            yield break;
        }
        foreach (var n in names.Where(n => n.StartsWith("itempreset/", StringComparison.OrdinalIgnoreCase)
                                           && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = packs.Read("Xml", n);
            if (!Encoding.UTF8.GetString(bytes).Contains("\"FD\"", StringComparison.OrdinalIgnoreCase)) continue;
            if (!long.TryParse(Path.GetFileNameWithoutExtension(n), out long id)) continue;
            if (ItemFiles.Of(packs).Model((int)id) is { } e && e.Element("slots")?.Elements("slot").Any(IsFd) == true) yield return e;
        }
    }

    static bool IsFd(XElement slot) => string.Equals((string)slot.Attribute("name"), "FD", StringComparison.OrdinalIgnoreCase);

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryMakeupModelHasADecalFileInTheTexturesArchive(string variable)
    {
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS case wants every makeup decal in the archive, the GMS2 case lists the ones GMS2 lacks");
        var packs = TestData.Packs(DataSets.Dir());
        bool gms2 = variable == "MS2_GMS2_DATA";
        int models = 0, placed = 0;
        var files = new HashSet<string>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (var row in FdRows(packs))
        {
            string id = (string)row.Attribute("id");
            var decal = CharacterDecal.Of(row);
            if (decal == null) { bad.Add($"model {id}: FD slot not first or no decal texture"); continue; }
            models++;
            if (decal.Customs.Count > 0) placed++;
            var entry = CharacterDecal.Entry(decal.Texture);
            if (entry == null) { bad.Add($"model {id}: {decal.Texture} is outside the textures folder"); continue; }
            files.Add(entry);
            if (!packs.Exists(CharacterDecal.Archive, entry)) missing.Add(entry);
            var raw = row.Element("slots").Elements("slot").First().Element("decal").Elements("custom").ToList();
            for (int i = 0; i < raw.Count; i++)
            {
                var p = ((string)raw[i].Attribute("position")).Split(',');
                var r = ((string)raw[i].Attribute("rotation")).Split(',');
                var c = decal.Customs[i];
                if (c.X != float.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture) || c.Y != float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) || c.Angle != float.Parse(r[2], System.Globalization.CultureInfo.InvariantCulture))
                    bad.Add($"model {id} custom {i}: ({c.X}, {c.Y}, {c.Angle}), data {raw[i]}");
            }
        }
        TestContext.Out.WriteLine($"{variable}: {models} makeup models ({placed} with placements), {files.Count} decal files, {missing.Count} not in the archive");
        Assert.That(bad, Is.Empty);
        Assert.That(models, Is.GreaterThan(200), "makeup models");
        Assert.That(missing, Is.EquivalentTo(gms2 ? Gms2Missing : new HashSet<string>()), "decal files not in the archive");
    }

    [Test]
    public void TheRecordsFloatsAreXYScaleAngle()
    {
        Assert.That(CharacterDecal.Transform(new[] { 0.1f, -0.2f, 0.8f, 0.785398f }), Is.EqualTo((0.1f, -0.2f, 0.785398f, 0.8f)));
        Assert.That(CharacterDecal.Transform(new[] { 0.1f, -0.2f, 0f, 0.5f }), Is.Null, "scale 0 puts no decal on");
        Assert.That(CharacterDecal.Transform(new[] { 0.1f, 0.2f, 1f }), Is.Null, "a record without the four floats");
        Assert.That(CharacterDecal.Transform(null), Is.Null);
    }

    [Test]
    public void TheDecalUvIsTexCoordTransform2D()
    {
        static void At(float u, float v, (float, float, float, float) t, float eu, float ev)
        {
            var (ou, ov) = CharacterDecal.DecalUv(u, v, t);
            Assert.That(ou, Is.EqualTo(eu).Within(1e-5f), $"u of ({u}, {v}) under {t}");
            Assert.That(ov, Is.EqualTo(ev).Within(1e-5f), $"v of ({u}, {v}) under {t}");
        }
        At(0.5f, 0.5f, (0f, 0f, 0f, 1f), 0.5f, 0.5f);           // the centre stays
        At(0.75f, 0.5f, (0f, 0f, 0f, 1f), 1.0f, 0.5f);          // u is doubled about the centre
        At(0.75f, 0.6f, (0.25f, 0.1f, 0f, 1f), 0.5f, 0.5f);     // the translation is the decal's centre
        At(0.5f, 0.75f, (0f, 0f, 0f, 2f), 0.5f, 0.625f);        // a larger scale shows a larger decal
        At(0.625f, 0.5f, (0f, 0f, MathF.PI / 2, 1f), 0.5f, 0.25f); // turned by -angle: (0.25, 0) -> (0, -0.25)
    }

    [Test]
    public void TheDecalFileIsItsEntryInTheTexturesArchive()
    {
        Assert.That(CharacterDecal.Entry("./Data/Resource/Model/Textures/Item_Makeup/10400001_Makeup.dds"), Is.EqualTo("item_makeup/10400001_makeup.dds"));
        Assert.That(CharacterDecal.Entry("Data\\Resource\\Model\\Textures\\Item_Makeup\\a.dds"), Is.EqualTo("item_makeup/a.dds"));
        Assert.That(CharacterDecal.Entry("./Data/Resource/Image/a.dds"), Is.Null);
        Assert.That(CharacterDecal.Of(XElement.Parse("<ItemModel><slots><slot name=\"FA\"/><slot name=\"FD\"><decal texture=\"x\"/></slot></slots></ItemModel>")),
            Is.Null, "only a model whose first slot is FD is a decal item (GetFirstGroupType)");
    }
}
