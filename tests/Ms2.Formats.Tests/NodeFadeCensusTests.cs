using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The meshes of the models SetNodeAlpha fades (characters, their items, npcs; NodeFade), per archive: the fade-marked ones
/// (no alpha controller, no 0x400 particle flag) with a glow map, whose glow pass reads the faded material alpha; the
/// unmarked ones, which the walk skips but the shadow culling drops with the faded root; and the meshes without an
/// NiMaterialProperty of their own under a node that has one, which they inherit (and the walk scales) in place of the
/// root's added one.
/// </summary>
[DataFixture]
public class NodeFadeCensusTests
{
    static readonly string[] Archives = { "Resource/Model/Character", "Resource/Model/Item", "Resource/Model/Npc" };

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryFadedModelMeshIsCounted(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        int all = 0;
        foreach (var archive in Archives)
        {
            int nifs = 0, failed = 0, meshes = 0, marked = 0, glow = 0, skipped = 0, inherit = 0, inheritNode = 0, inheritNodeCtl = 0;
            var glowNifs = new HashSet<string>(); var skipNifs = new HashSet<string>(); var nodeNifs = new HashSet<string>();
            var examples = new List<string>();
            foreach (var entry in packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.Ordinal)))
            {
                nifs++;
                NifFile nif; ModelData md;
                try { nif = NifFile.Load(spec, packs.Read(archive, entry)); md = ModelData.Load(nif); } catch (Exception) { failed++; continue; }
                var B = nif.Blocks;
                var parent = new Dictionary<int, int>();
                for (int i = 0; i < B.Count; i++)
                    if (B[i].Has("Children"))
                        foreach (var c in B[i].Ints("Children")) if (c >= 0) parent.TryAdd((int)c, i);
                foreach (var m in md.Meshes)
                {
                    meshes++;
                    bool mark = m.AlphaAnim == null && !m.HasAlphaController && (m.Flags & 0x400) == 0;
                    if (!mark) { skipped++; skipNifs.Add(entry); continue; }
                    marked++;
                    if (m.Textures.ContainsKey("glow")) { glow++; glowNifs.Add(entry); }
                    if (m.Diffuse != null) continue;
                    inherit++;
                    for (int n = m.Block, guard = 0; parent.TryGetValue(n, out int up) && guard < 256; guard++)
                    {
                        n = up;
                        int mat = B[n].Has("Properties") ? B[n].Ints("Properties").Where(p => p >= 0).Select(p => (int)p).FirstOrDefault(p => B[p].Type == "NiMaterialProperty", -1) : -1;
                        if (mat < 0) continue;
                        inheritNode++; nodeNifs.Add(entry);
                        if (B[mat].IntOr("Controller", -1) >= 0) inheritNodeCtl++;
                        if (examples.Count < 8) examples.Add($"{entry} {m.Name} under {nif.Name(n)} (alpha {B[mat].Float("Alpha")})");
                        break;
                    }
                }
            }
            all += meshes;
            TestContext.Out.WriteLine($"{env} {archive}: {nifs} nifs ({failed} not read), {meshes} meshes; marked {marked}, with a glow map {glow} in {glowNifs.Count} nifs;"
                + $" skipped by the walk {skipped} in {skipNifs.Count} nifs; no own material {inherit}, of which under a node material {inheritNode} in {nodeNifs.Count} nifs ({inheritNodeCtl} with a controller)");
            foreach (var e in examples) TestContext.Out.WriteLine($"  {e}");
        }
        Assert.That(all, Is.GreaterThan(0));
    }
}
