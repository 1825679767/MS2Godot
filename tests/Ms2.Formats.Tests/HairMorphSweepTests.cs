using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every hair (item model 102, slot HR) asset's meshes named "HR:0", "HR0:0" and "HR1:1", nif and kfm, both data sets.
/// CNifModel::vfunc_10 (nifmodel.cpp:195-207; CKfmModel::vfunc_10, kfmmodel.cpp:454-473) sets their morph weight on every
/// root of a hair model to the hair's part scale 0, 0 and 1 (GetPartScale, itemugcmesh.cpp:321-345: CHairExtraData m_fScale),
/// when the model loads and when a part scale changes. SetMorphWeight (unit_1411673f0_equipmodelpartscenehelpers.cpp:135-156)
/// writes every target weight of the mesh's NiMorphWeightsController (NiMorphWeightsController.cpp:192-250, target 0 kept at
/// 1 with relative targets), and the write stays drawn for a CLAMP controller on app time (see <see cref="CapMorphSweepTests"/>).
/// EquipApplier.WeightHair draws ModelMesh.HairMorph at the part scale (HairMorphMath).
/// This test fails when a hair morph appears that this does not cover: a skinned one (ModelData.Load keeps no CPU morph for
/// it), a controller that rewrites the weights each frame, keyed target weights, a second mesh of one name in one file
/// (GetObjectByName finds the first), or a mesh ModelData.Load keeps no HairMorph for.
/// </summary>
[DataFixture]
public class HairMorphSweepTests
{
    const string ItemArchive = "Resource/Model/Item";
    const long AppInit = 0x1, Active = 0x8, ManagerControlled = 0x20;

    [Test, GameData]
    public void EveryHairHrMorphTakesThePartScale()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        const int prefix = 102;
        string xmlEntry = $"itemmodel/{prefix}.xml";
        var x = packs.Exists("Xml", xmlEntry) ? PackXml.Parse(packs.Read("Xml", xmlEntry)) : PerFileTable.ItemModels(packs, prefix);
        int hairs = 0, assets = 0, named = 0, scaled = 0;
        var byName = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var models = new HashSet<string>(StringComparer.Ordinal);
        var nifs = new Dictionary<string, NifFile>(StringComparer.Ordinal);
        var loaded = new Dictionary<string, ModelData>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (var im in x?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            foreach (var slot in im.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
            {
                if ((string)slot.Attribute("name") != "HR") continue;
                hairs++;
                bool modelHas = false;
                foreach (var a in slot.Elements("asset"))
                {
                    if (items.Entry((string)a.Attribute("name") ?? "") is not { } e || !packs.Exists(ItemArchive, e)) continue;
                    assets++;
                    if (!nifs.TryGetValue(e, out var nif))
                    {
                        try { nif = NifFile.Load(spec, packs.Read(ItemArchive, e)); } catch (Exception) { nif = null; }
                        nifs[e] = nif;
                    }
                    if (nif == null) continue;
                    var B = nif.Blocks;
                    var inFile = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < B.Count; i++)
                    {
                        string name = nif.Name(i);
                        if (HairMorphMath.PartOf(name) < 0) continue;
                        named++;
                        var mb = B[i];
                        NifStruct mod = null; bool skinned = false;
                        foreach (var m in mb.Ints("Modifiers") ?? Array.Empty<long>())
                        {
                            if (m >= 0 && B[(int)m].Type == "NiMorphMeshModifier") mod = B[(int)m];
                            if (m >= 0 && B[(int)m].Type == "NiSkinningMeshModifier") skinned = true;
                        }
                        if (mod == null) continue;    // SetMorphWeight finds no NiMorphWeightsController: no write
                        modelHas = true;
                        if (!seen.Add(e + "#" + i)) continue;
                        byName[name] = byName.GetValueOrDefault(name) + 1;
                        string what = $"{im.Attribute("id")?.Value} {e} '{name}': modifier flags {mod.IntOr("Flags", 0)}, {mod.IntOr("Num Targets", 0)} targets";
                        if (!inFile.Add(name)) bad.Add($"{what}: a second '{name}' with a morph (block {i}); GetObjectByName finds the first");
                        if (skinned) { bad.Add(what + ": skinned, ModelData.Load keeps no CPU morph for it"); continue; }
                        NifStruct ctl = null;
                        for (long c = mb.IntOr("Controller", -1), g = 0; c >= 0 && g < 16; g++)
                        {
                            var cb = B[(int)c];
                            c = cb.IntOr("Next Controller", -1);
                            if (cb.Type == "NiMorphWeightsController") { ctl = cb; break; }
                        }
                        if (ctl == null) { bad.Add(what + ": no NiMorphWeightsController (the stored weights are drawn, SetMorphWeight finds none)"); continue; }
                        long flags = ctl.IntOr("Flags", 0);
                        var ips = ctl.Ints("Interpolators");
                        int cycle = (int)((flags >> 1) & 3);
                        bool runs = (flags & Active) != 0 && (flags & ManagerControlled) == 0 && ctl.Float("Stop Time") > ctl.Float("Start Time");
                        if (runs && (cycle != 2 || (flags & AppInit) != 0))
                            bad.Add($"{what}: controller flags 0x{flags:x} rewrite the weights each frame, the part scale lasts one frame");
                        for (int t = 1; t < ips.Length; t++)
                            if (ips[t] >= 0 && B[(int)ips[t]].IntOr("Data", -1) >= 0)
                                bad.Add($"{what}: target {t} has keyed weights, ModelMesh.HairMorph is not kept for it");
                        if (!loaded.TryGetValue(e, out var md))
                        {
                            try { md = ModelData.Load(nif); } catch (Exception) { md = null; }
                            loaded[e] = md;
                        }
                        if (md?.Meshes.FirstOrDefault(m => m.Block == i) is not { HairMorph: { } hm })
                            bad.Add($"{what}: ModelData.Load keeps no HairMorph for block {i}");
                        else if (hm.Base == null || hm.Deltas.Length != mod.IntOr("Num Targets", 0) - 1 || hm.Deltas.Any(d => d?.Length != hm.Base.Length))
                            bad.Add($"{what}: HairMorph has {hm.Deltas.Length} targets past target 0, the modifier {mod.IntOr("Num Targets", 0)}");
                    }
                }
                if (modelHas && models.Add((string)im.Attribute("id") ?? ""))
                    if (HairPlacement.UsesScale(im.Element("customize"))) scaled++;
            }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {hairs} hair models, {assets} assets, {named} HR-named meshes; "
            + $"{models.Count} hair models with an HR morph ({scaled} take the packet scale); morph meshes by name: "
            + string.Join(", ", byName.Select(kv => $"{kv.Key} {kv.Value}")));
        Assert.That(hairs, Is.GreaterThan(0));
        Assert.That(byName.Keys, Is.EquivalentTo(new[] { "HR0:0", "HR1:1", "HR:0" }), "the data has morphs on all three names");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
