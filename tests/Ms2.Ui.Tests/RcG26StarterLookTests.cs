using System.Reflection;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Look;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// G26 — starter look itempreset (D11): GMS2 has no itemmodel/ folder; itempreset/1/12/11200001.xml is the model source.
/// game/scripts/character/ItemLook.cs StarterLook (linked into this project, as the Net tests link their game sources) reads
/// the item and model rows through Ms2.Ui.Items.ItemFiles, which reads the KMS files where the pack has them and the GMS2
/// per-item files otherwise. Before, it read the KMS files only: on GMS2 data no item had a genderLimit and the female look
/// wore the male base face 10300001, hair 10200001 and the male starter outfit.
/// </summary>
[DataFixture]
public class RcG26StarterLookTests
{
    static XElement Model(PackSet packs, int id)
    {
        var m = typeof(StarterLook).GetMethod("Model", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(m, Is.Not.Null, "StarterLook.Model");
        return (XElement)m.Invoke(null, new object[] { packs, id });
    }

    static string Asset(XElement model) =>
        (string)model?.Element("slots")?.Elements("slot").SelectMany(s => s.Elements("asset")).FirstOrDefault()?.Attribute("name");

    [Test]
    [GameData("kms")]
    public void TheKmsItemModelIsUnchanged()
    {
        using var packs = new PackSet(DataSets.Dir());
        var model = Model(packs, 11200001);
        Assert.That(model, Is.Not.Null, "kms itemmodel/112.xml");
        Assert.That(Asset(model), Is.EqualTo("Data/Resource/Model/Item/1/12/11200001_C_Sapphire.nif"));
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2StarterLookFindsThePresetModel()
    {
        using var packs = new PackSet(DataSets.Dir());
        var model = Model(packs, 11200001);
        Assert.That(model, Is.Not.Null, "gms/itempreset/1/12/11200001.xml");
        Assert.That(Asset(model), Is.EqualTo("Data/Resource/Model/Item/1/12/11200001_C_Sapphire.nif"));
        // and the Ui reader reads the same preset
        var asset = new Ms2.Ui.Items.ItemModelTable(packs).GetAssets(11200001).FirstOrDefault();
        Assert.That(asset?.Name, Is.EqualTo("Data/Resource/Model/Item/1/12/11200001_C_Sapphire.nif"));
    }

    /// <summary>
    /// The GMS2 data, both genders of every job: each starter item's colour is its colour head's (ItemFiles.ColourHead: the
    /// preset's where it names a palette, else the item file's own), and most starter items are dyed by their own file, as
    /// their presets name no palette.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void TheGms2StarterColoursAreTheirColourHeads()
    {
        using var packs = new PackSet(DataSets.Dir());
        var jobs = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/defaultitems.xml")).Root.Elements("key")
            .Select(k => int.TryParse((string)k.Attribute("jobCode"), out int j) ? j : 0).Where(j => j != 0).Distinct().ToList();
        var palettes = new ColorPalettes(packs);
        var files = new Ms2.Ui.Items.ItemFiles(packs);
        int items = 0, dyed = 0, byOwn = 0;
        foreach (var job in jobs)
            for (int gender = 0; gender < 2; gender++)
                foreach (var it in StarterLook.Build(packs, gender, job).items)
                {
                    var data = files.Item(it.Id);
                    Assert.That(data, Is.Not.Null, $"item {it.Id}");
                    int preset = int.TryParse((string)data.Descendants("tool").FirstOrDefault()?.Attribute("itemPreset"), out int p) && p != 0 ? p : it.Id;
                    var model = files.Model(preset)?.Element("customize");
                    static bool Named(XElement x) => Ms2.Ui.Items.ItemData.Atoi((string)x?.Attribute("colorPalette") ?? "0") != 0;
                    var c = Named(model) ? model : Named(data.Element("customize")) ? data.Element("customize") : model;
                    int.TryParse((string)c?.Attribute("colorPalette"), out int pal);
                    int.TryParse((string)c?.Attribute("defaultColorIndex"), out int idx);
                    var expect = (string)c?.Attribute("color") == "1" && pal != 0 ? palettes.Equip(pal, idx) ?? default : default;
                    Assert.That(it.Color, Is.EqualTo(expect), $"job {job} gender {gender} {it.Slot} {it.Id}");
                    items++;
                    if (expect.PaletteId != 0) dyed++;
                    if (c != null && c != model) byOwn++;
                }
        TestContext.Out.WriteLine($"{jobs.Count} jobs: {items} starter items, {dyed} dyed, {byOwn} by their own file");
        Assert.That(dyed, Is.GreaterThan(items / 2));
        Assert.That(byOwn, Is.GreaterThan(items / 2));
    }

    /// <summary>Every starter look of the data: a top and bottom outfit (slots CL and PA) is worn without trousers, as
    /// CItemDefaultData::GetCreateItems (@0x140584ff0) leaves them out; any other top comes with some. On KMS data every top still
    /// comes with some (the open point at StarterLook.Build).</summary>
    [Test]
    [GameData]
    public void AStarterOverallIsWornWithoutTrousers()
    {
        using var packs = new PackSet(DataSets.Dir());
        var doc = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/defaultitems.xml"));
        var jobs = doc.Root.Elements("key").Select(k => int.TryParse((string)k.Attribute("jobCode"), out int j) ? j : 0).Where(j => j != 0).Distinct().ToList();
        var items = new Ms2.Ui.Items.ItemDataTable(packs);
        bool gms2 = Ms2.Ui.LobbyFeatures.LocaleOf(packs) == "NA";
        var overalls = new List<int>();
        int tops = 0;
        foreach (var job in jobs)
            for (int gender = 0; gender < 2; gender++)
            {
                var look = StarterLook.Build(packs, gender, job).items;
                if (look.Find(i => i.Slot == EquipSlot.CL) is not { } top) continue;
                bool overall = items.Get(top.Id).EquipSubtype == 0x16;
                if (overall) overalls.Add(job); else tops++;
                Assert.That(look.Exists(i => i.Slot == EquipSlot.PA), Is.EqualTo(!(gms2 && overall)), $"job {job} gender {gender} top {top.Id}");
            }
        TestContext.Out.WriteLine($"{jobs.Count} jobs, {tops} looks with a top, overalls for jobs {string.Join(" ", overalls.Distinct())}");
        Assert.That(tops + overalls.Count, Is.GreaterThan(0));
    }

    [Test]
    [GameData("kms")]
    public void TheKmsLooksFitTheirGender() => LooksFitTheirGender(DataSets.Dir());

    [Test]
    [GameData("gms2")]
    public void TheGms2LooksFitTheirGender() => LooksFitTheirGender(DataSets.Dir());

    /// <summary>
    /// Both genders' look for every job of table/defaultitems.xml: the face and hair are worn, and every face, hair and
    /// outfit is in the data and fits the gender (itemdata genderLimit 2 or the gender).
    /// </summary>
    static void LooksFitTheirGender(string dir)
    {
        using var packs = new PackSet(dir);
        var jobs = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/defaultitems.xml")).Root.Elements("key")
            .Select(k => int.TryParse((string)k.Attribute("jobCode"), out int j) ? j : 0).Where(j => j != 0).Distinct().ToList();
        Assert.That(jobs, Is.Not.Empty);
        var files = new Ms2.Ui.Items.ItemFiles(packs);
        var wrong = new List<string>();
        foreach (var job in jobs)
            for (int gender = 0; gender < 2; gender++)
            {
                var (items, _) = StarterLook.Build(packs, gender, job);
                foreach (var slot in new[] { EquipSlot.FA, EquipSlot.HR })
                    if (items.All(i => i.Slot != slot)) wrong.Add($"job {job} gender {gender}: no {slot}");
                foreach (var it in items.Where(i => i.Slot is EquipSlot.FA or EquipSlot.HR or EquipSlot.CL or EquipSlot.PA or EquipSlot.SH))
                {
                    var data = files.Item(it.Id);
                    if (data == null) { wrong.Add($"job {job} gender {gender}: {it.Slot} {it.Id} not in the data"); continue; }
                    var limit = data.Element("environment")?.Element("limit") ?? data.Descendants("limit").FirstOrDefault();
                    int g = int.TryParse((string)limit?.Attribute("genderLimit"), out int v) ? v : 2;
                    if (g != 2 && g != gender) wrong.Add($"job {job} gender {gender}: {it.Slot} {it.Id} is of gender {g}");
                }
            }
        Assert.That(wrong, Is.Empty);
    }
}
