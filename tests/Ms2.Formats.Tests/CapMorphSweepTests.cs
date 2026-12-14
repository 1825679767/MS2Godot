using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every cap (item model 113, slot CP) asset's "Editable Mesh", nif and kfm, both data sets. CEquipment::FUN_1411e5c10
/// (equipment.cpp:2833) sets that node's morph weight on every root of a cap without capAttach to CCapExtraData m_f58:
/// SetMorphWeight (unit_1411673f0_equipmodelpartscenehelpers.cpp:135-156) calls UpdateValue(t, m_f58, i) on every
/// interpolator index of the node's NiMorphWeightsController, which writes every target weight once the last index is in
/// (NiMorphWeightsController.cpp:192-250; target 0 stays 1 with relative targets). m_f58 is a random value of the item
/// model's first scale list, 1.0 without one (CCapExtraData::vfunc_4, itemextradata.cpp:760, itemdatastruct.cpp:456-461).
///
/// The write is what is drawn: SetMorphWeight's own Update and every later one return early while the controller's scaled
/// time stays the same (NiTimeController::DontDoUpdate with COMPUTESCALEDTIME, NiTimeController.inl:152-168), and a CLAMP
/// controller on app time takes the whole game time on its first update (ComputeScaledTime, NiTimeController.cpp:97-230,
/// fDeltaTime = fTime), so it holds its stop time from then on. An inactive or manager controlled one never rewrites them.
/// EquipApplier.PlaceCap draws ModelMesh.CapMorph at m_f58 (CapPlacementMath.MorphedPositions).
/// This test fails when an "Editable Mesh" morph appears that this does not cover: a controller that rewrites the weights
/// each frame (active, not manager controlled, a span, and LOOP, REVERSE or app-init), keyed target weights, a second
/// such mesh in one file (GetObjectByName finds the first), or a mesh ModelData.Load keeps no CapMorph for.
/// </summary>
[DataFixture]
public class CapMorphSweepTests
{
    const string ItemArchive = "Resource/Model/Item";
    const long AppInit = 0x1, Active = 0x8, ManagerControlled = 0x20;

    [Test, GameData]
    public void EveryCapEditableMeshMorphTakesTheCapWeight()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        const int prefix = 113;
        string xmlEntry = $"itemmodel/{prefix}.xml";
        var x = packs.Exists("Xml", xmlEntry) ? PackXml.Parse(packs.Read("Xml", xmlEntry)) : PerFileTable.ItemModels(packs, prefix);
        int caps = 0, assets = 0, named = 0, morphed = 0;
        var nifs = new Dictionary<string, NifFile>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<string>();
        var bad = new List<string>();
        foreach (var im in x?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            foreach (var slot in im.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
            {
                if ((string)slot.Attribute("name") != "CP") continue;
                caps++;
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
                    int inFile = 0;
                    for (int i = 0; i < B.Count; i++)
                    {
                        if (nif.Name(i) != CapPlacementMath.MorphMeshName) continue;
                        named++;
                        var mb = B[i];
                        NifStruct mod = null;
                        foreach (var m in mb.Ints("Modifiers") ?? Array.Empty<long>())
                            if (m >= 0 && B[(int)m].Type == "NiMorphMeshModifier") { mod = B[(int)m]; break; }
                        if (mod == null) continue;    // SetMorphWeight finds no NiMorphWeightsController: no write
                        morphed++;
                        if (!seen.Add(e + "#" + i)) continue;
                        if (++inFile > 1) bad.Add($"{e}: a second \"Editable Mesh\" with a morph (block {i}); GetObjectByName finds the first");
                        NifStruct ctl = null;
                        for (long c = mb.IntOr("Controller", -1), g = 0; c >= 0 && g < 16; g++)
                        {
                            var cb = B[(int)c];
                            c = cb.IntOr("Next Controller", -1);
                            if (cb.Type == "NiMorphWeightsController") { ctl = cb; break; }
                        }
                        string scales = string.Join(";", slot.Elements("scale").Select(s => (string)s.Attribute("value") ?? ""));
                        string what = $"{im.Attribute("id")?.Value} {e}: modifier flags {mod.IntOr("Flags", 0)}, {mod.IntOr("Num Targets", 0)} targets, scale [{scales}]";
                        if (ctl == null) { bad.Add(what + ": no NiMorphWeightsController (the stored weights are drawn, SetMorphWeight finds none)"); continue; }
                        long flags = ctl.IntOr("Flags", 0);
                        var ips = ctl.Ints("Interpolators");
                        string kinds = string.Join(",", ips.Select(k => k < 0 ? "none" : B[(int)k].Type != "NiFloatInterpolator" ? B[(int)k].Type
                            : B[(int)k].IntOr("Data", -1) >= 0 ? "keys" : $"value {B[(int)k].Float("Value"):0.###}"));
                        found.Add($"{what}, controller flags 0x{flags:x} [{kinds}]");
                        int cycle = (int)((flags >> 1) & 3);
                        bool runs = (flags & Active) != 0 && (flags & ManagerControlled) == 0 && ctl.Float("Stop Time") > ctl.Float("Start Time");
                        if (runs && (cycle != 2 || (flags & AppInit) != 0))
                            bad.Add($"{what}: controller flags 0x{flags:x} rewrite the weights each frame, m_f58 lasts one frame");
                        for (int t = 1; t < ips.Length; t++)
                            if (ips[t] >= 0 && B[(int)ips[t]].IntOr("Data", -1) >= 0)
                                bad.Add($"{what}: target {t} has keyed weights [{kinds}], ModelMesh.CapMorph is not kept for it");
                        ModelData md = null;
                        try { md = ModelData.Load(nif); } catch (Exception) { }
                        if (md?.Meshes.FirstOrDefault(m => m.Block == i) is not { CapMorph: { } cm })
                            bad.Add($"{what}: ModelData.Load keeps no CapMorph for block {i}");
                        else if (cm.Base == null || cm.Deltas.Length != mod.IntOr("Num Targets", 0) - 1)
                            bad.Add($"{what}: CapMorph has {cm.Deltas.Length} targets past target 0, the modifier {mod.IntOr("Num Targets", 0)}");
                    }
                }
            }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {caps} cap models, {assets} assets, {named} \"Editable Mesh\" nodes, {morphed} with a morph");
        foreach (var l in found) TestContext.Progress.WriteLine("  " + l);
        Assert.That(caps, Is.GreaterThan(0));
        Assert.That(found, Is.Not.Empty, "the data has a cap with an \"Editable Mesh\" morph (11300050, the junior evil horn)");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
