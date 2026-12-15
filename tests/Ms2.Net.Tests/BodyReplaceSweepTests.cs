using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The body meshes every replace="1" asset takes (WornEquips.Replaces, CEquipment::FUN_1411e99a0 equipment.cpp:2511-2528),
/// swept over every item model and both bodies.</summary>
[DataFixture]
public class BodyReplaceSweepTests
{
    const string ItemDir = "Data/Resource/Model/Item/";

    [Test, GameData]
    public void EveryReplaceAssetTakesTheBodyMeshesOfItsPartNameOnly()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(SkillSequenceSweepTests.NifXml());
        var bodies = new List<string>[2];
        foreach (var (g, e) in new[] { (0, "male/m_body.nif"), (1, "female/f_body.nif") })
            bodies[g] = ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Character", e))).Meshes.Select(m => m.FileName ?? m.Name).ToList();
        // the retail frame's female body: FA_EA among the meshes a face leaves drawn
        Assert.That(bodies[1], Does.Contain("FA_EA").And.Contain("FA_Skin").And.Contain("FA"));

        var taken = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var faceNifs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int assets = 0;
        for (int prefix = 100; prefix < 1000; prefix++)
        {
            string entry = $"itemmodel/{prefix}.xml";
            XDocument x = packs.Exists("Xml", entry) ? PackXml.Parse(packs.Read("Xml", entry)) : PerFileTable.ItemModels(packs, prefix);
            foreach (var slot in x?.Descendants("slot") ?? Enumerable.Empty<XElement>())
                foreach (var a in slot.Elements("asset"))
                {
                    if ((string)a.Attribute("replace") != "1") continue;
                    assets++;
                    string part = (string)a.Attribute("targetnode") ?? "";
                    for (int g = 0; g < 2; g++)
                    {
                        if (!AssetGender.Matches((string)a.Attribute("gender"), g)) continue;
                        foreach (var m in bodies[g])
                            if (WornEquips.Replaces(part, m)) { string k = $"{part} g{g} {m}"; taken[k] = taken.GetValueOrDefault(k) + 1; }
                    }
                    if (part == "FA") faceNifs.Add((string)a.Attribute("name") ?? "");
                }
        }
        TestContext.Out.WriteLine($"{assets} replace assets; taken: " + string.Join(" | ", taken.Select(kv => $"{kv.Key} x{kv.Value}")));
        Assert.That(assets, Is.GreaterThan(1000));
        foreach (var k in taken.Keys)
        {
            var f = k.Split(' ');
            // a body mesh goes only under its own part name: the name itself or the name plus a client suffix
            Assert.That(f[2] == f[0] || WornEquips.MeshSuffixes.Contains(f[2][f[0].Length..]), Is.True, k);
            // the ears go only under an ear asset (targetnode FA_EA), never under a face
            if (f[2] == "FA_EA") Assert.That(f[0], Is.EqualTo("FA_EA"), k);
        }
        Assert.That(taken.Keys, Does.Contain("FA g1 FA_Skin").And.Contain("FA g1 FA").And.Contain("HR g1 HR").And.Contain("SH g1 SH")
            .And.Contain("CL g1 CL_Skin").And.Contain("CL g1 CL_Bra").And.Contain("PA g1 PA_Skin").And.Contain("PA g1 PA_Panty"));
        Assert.That(taken.Keys, Has.None.StartWith("FA g0 FA_EA").And.None.StartWith("FA g1 FA_EA"));

        // a face asset brings no ear mesh of its own, so the body's ears are the ones drawn under it
        int loaded = 0;
        foreach (var name in faceNifs)
        {
            if (!name.StartsWith(ItemDir, StringComparison.OrdinalIgnoreCase)) continue;
            string e = name[ItemDir.Length..];
            if (!packs.Exists("Resource/Model/Item", e)) continue;
            var meshes = ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Item", e)), keepCulledSubtrees: true).Meshes;
            loaded++;
            Assert.That(meshes.Select(m => m.FileName ?? m.Name), Has.None.EqualTo("FA_EA"), name);
        }
        TestContext.Out.WriteLine($"{loaded} of {faceNifs.Count} face nifs loaded");
        Assert.That(loaded, Is.EqualTo(faceNifs.Count).And.GreaterThan(0));   // the faces share a few nifs (texture variants)
    }
}
