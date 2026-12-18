using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The client's shimmer subtrees (<see cref="ModelData.TaggedShimmer"/>, FUN_1415681c0 @0x1415681c0): every mesh under a node
/// whose UserPropBuffer contains "shimmer" is a shimmer mesh (<see cref="ModelMesh.Shimmer"/>), which the scene never draws
/// as colour (ms2renderlistprocessor.cpp:198, :693); no other mesh is.
/// </summary>
[DataFixture]
public class ShimmerTagTests
{
    static readonly string[] Archives = { "Resource/Model/Map", "Resource/Model/Effect", "Resource/Model/Item", "Resource/Model/Npc", "Resource/Model/Character" };

    // the raw NIF names the word somewhere (its strings are plain ASCII), so only those need a full load
    static bool MentionsShimmer(byte[] raw)
    {
        ReadOnlySpan<byte> w = "shimmer"u8;
        for (int i = 0; i + w.Length <= raw.Length; i++)
        {
            int k = 0;
            while (k < w.Length && (raw[i + k] | 0x20) == w[k]) k++;
            if (k == w.Length) return true;
        }
        return false;
    }

    // the block and every node above it: the client's walk tags the first tagged node's whole subtree
    static bool UnderTag(NifFile nif, Dictionary<int, int> parent, int block)
    {
        for (int at = block; ; )
        {
            if (ModelData.TaggedShimmer(nif, at)) return true;
            if (!parent.TryGetValue(at, out at)) return false;
        }
    }

    static Dictionary<int, int> Parents(NifFile nif)
    {
        var parent = new Dictionary<int, int>();
        for (int i = 0; i < nif.Blocks.Count; i++)
            if (nif.Blocks[i].Has("Children"))
                foreach (var c in nif.Blocks[i].Ints("Children"))
                    if (c >= 0) parent[(int)c] = i;
        return parent;
    }

    /// <summary>Every mesh under a "shimmer" tag is marked, and no other: the Lavaworks heat haze boxes (eff_ca_shimmer_01) and the
    /// effect NIFs with a shimmer part.</summary>
    [Test, GameData]
    public void EveryTaggedMeshIsShimmerAndNoOther()
    {
        var (packs, spec) = NifEnv.Open();
        int nifs = 0, tagged = 0, meshes = 0;
        var bad = new List<string>();
        var list = new StringBuilder();
        foreach (var archive in Archives)
            foreach (var entry in packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
            {
                var raw = packs.Read(archive, entry);
                if (!MentionsShimmer(raw)) continue;
                NifFile nif; ModelData md;
                try { nif = NifFile.Load(spec, raw); md = ModelData.Load(nif); }
                catch (Exception) { continue; }
                nifs++;
                var parent = Parents(nif);
                int here = 0;
                foreach (var m in md.Meshes)
                {
                    bool want = UnderTag(nif, parent, m.Block);
                    if (m.Shimmer) { meshes++; here++; }
                    if (m.Shimmer != want && bad.Count < 20) bad.Add($"{archive}/{entry} {m.Name}: Shimmer {m.Shimmer}, tagged {want}");
                }
                if (here > 0) { tagged++; list.AppendLine($"  {archive}/{entry}: {here} of {md.Meshes.Count} meshes"); }
            }
        TestContext.Progress.WriteLine($"nifs naming shimmer {nifs}, with shimmer meshes {tagged}, shimmer meshes {meshes}\n{list}");
        Assert.That(tagged, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty);
    }

    /// <summary>Census of the shimmer meshes that draw a glow mask (GitHub issue #191): the glow click walks the visible array
    /// through NiShaderSortProcessor (SetUseMS2List(0), CreateGlowClick @0x1416a92e0, postprocessingservice.cpp:2834;
    /// MS2MaterialSwapProcessor::PreRenderProcessList @0x1414cfc00, ms2materialswapprocessor.cpp:79-90), so a shimmer mesh
    /// with a glow map and a blend the glow click keeps draws its glow as any mesh does. Counts per archive the shimmer meshes,
    /// those with a glow map and those whose blend keeps it (no blend, or SRCALPHA / INVSRCALPHA); effects through
    /// EffectScene.GlowMask.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ShimmerGlowCensus(string env)
    {
        var dir = DataSets.Dir();
        using var packs = new Ms2.Formats.Pack.PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        int effectGlow = 0, masterGlow = 0, failed = 0;
        var effectNifs = new List<string>();
        var keptBy = new Dictionary<string, int>();
        foreach (var archive in Archives)
        {
            int nifs = 0, shimmer = 0, glowMap = 0, kept = 0;
            var examples = new List<string>();
            var dropped = new List<string>();
            foreach (var entry in packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
            {
                var raw = packs.Read(archive, entry);
                if (!MentionsShimmer(raw)) continue;
                NifFile nif; ModelData md;
                try { nif = NifFile.Load(spec, raw); md = ModelData.Load(nif); }
                catch (Exception ex) { failed++; TestContext.Out.WriteLine($"{env}: load failed {archive}/{entry}: {ex.Message}"); continue; }
                nifs++;
                bool here = false;
                int keptHere = 0;
                foreach (var m in md.Meshes)
                {
                    if (!m.Shimmer) continue;
                    shimmer++;
                    if (!m.Textures.ContainsKey("glow")) continue;
                    glowMap++;
                    if (m.AlphaBlendOn && !(((m.AlphaFlags >> 1) & 15) == 6 && ((m.AlphaFlags >> 5) & 15) == 7))
                    {
                        dropped.Add($"{entry} {m.Name} blend {(m.AlphaFlags >> 1) & 15}/{(m.AlphaFlags >> 5) & 15}");
                        continue;
                    }
                    kept++; keptHere++; here = true;
                }
                if (here && examples.Count < 8) examples.Add(entry);
                if (archive == "Resource/Model/Effect")
                {
                    EffectScene sc;
                    try { sc = EffectScene.Load(nif); }
                    catch (Exception ex) { failed++; TestContext.Out.WriteLine($"{env}: effect scene failed {entry}: {ex.Message}"); continue; }
                    var masks = sc.Meshes.Where(em => em.Mesh?.Shimmer == true && em.GlowMask).ToList();
                    int n = masks.Count;
                    if (n > 0) { effectGlow += n; effectNifs.Add($"{entry} ({n})"); }
                    // the scene also holds the mesh particles' master meshes (ModelData.Load keepMasterParticles), which the
                    // model's mesh list leaves out: their glow twins draw on the particles' clones (EffectInstance.BuildClone)
                    var masters = masks.Where(em => em.Master).ToList();
                    masterGlow += masters.Count;
                    if (masters.Count > 0)
                        TestContext.Out.WriteLine($"{env}:   mesh particle masters with a glow mask in {entry}: " +
                            string.Join(", ", masters.Select(em => $"{em.Mesh.Name} (node {em.Node})")));
                    Assert.That(n - masters.Count, Is.EqualTo(keptHere), entry);
                }
            }
            keptBy[archive] = kept;
            TestContext.Out.WriteLine($"{env}: {archive}: nifs naming shimmer {nifs}, shimmer meshes {shimmer}, with a glow map {glowMap}, glow kept {kept}; e.g. {string.Join(", ", examples)}");
            foreach (var d in dropped) TestContext.Out.WriteLine($"{env}:   dropped (blend src/dst) {d}");
        }
        TestContext.Out.WriteLine($"{env}: effect shimmer meshes drawing a glow mask {effectGlow} in {effectNifs.Count} nifs, {masterGlow} of them mesh particle masters");
        foreach (var e in effectNifs) TestContext.Out.WriteLine($"{env}:   {e}");
        Assert.That(failed, Is.Zero, "nifs that fail to load");
        Assert.That(effectNifs.Any(e => e.Contains("eff_wizard_magicarmor", StringComparison.OrdinalIgnoreCase)), Is.True);
        // floors from the census on both data sets (KMS 194, GMS2 190 effect meshes kept; 30 map meshes on both): a reader
        // regression that drops shimmer tags or glow slots shows here
        Assert.That(keptBy["Resource/Model/Effect"], Is.GreaterThanOrEqualTo(env == "MS2_DATA" ? 194 : 190));
        Assert.That(keptBy["Resource/Model/Map"], Is.EqualTo(30));
    }

    /// <summary>A shimmer block that names an _HO technique still draws through the shimmer material (EffectMesh.Ho is null):
    /// the shimmer pass swaps every shimmer object's material (unit_14150c5e0.cpp:121-125, :165-169). The hoverboard's
    /// meshes and the portal's particle system name one.</summary>
    [Test, GameData]
    public void ShimmerBlocksTakeNoHoTechnique()
    {
        var (packs, spec) = NifEnv.Open();
        var board = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", "ch/fly/40400040_f_hooverboard_idle_a.nif")));
        var hazy = board.Meshes.Where(m => m.Mesh?.Shimmer == true).ToList();
        Assert.That(hazy, Is.Not.Empty);
        Assert.That(hazy.Select(m => HoTechnique.Of(m.Mesh.Material)), Has.Some.Not.Null);   // the block names a technique
        Assert.That(hazy.Select(m => m.Ho), Has.All.Null);
        var portal = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", "bg/common/eff_uw_potral_b01.nif")));
        var sys = portal.Systems.Where(s => s.Material?.Mesh?.Shimmer == true).ToList();
        Assert.That(sys, Is.Not.Empty);
        Assert.That(sys.Select(s => s.Material.Ho), Has.All.Null);
    }

    /// <summary>&lt;optimize fastshimmer&gt; (fielddatacli.cpp:289): the Lavaworks field (02000086) draws every shimmer mesh with the
    /// scene as occluders (mode 0) in both data sets; a field without the element keeps the default 1 (near the player only).</summary>
    [Test, GameData]
    public void FastShimmerModeIsReadPerField()
    {
        var (packs, _) = NifEnv.Open();
        Assert.That(FieldData.FindById(packs, 2000086)?.FastShimmer, Is.EqualTo(0));
        Assert.That(FieldData.FindById(packs, 2000001)?.FastShimmer, Is.EqualTo(1));
        var modes = new SortedDictionary<int, int>();
        foreach (var fd in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            if (FieldData.FromEntry(packs, fd) is not { } f) continue;   // no environment xblock
            modes[f.FastShimmer] = modes.GetValueOrDefault(f.FastShimmer) + 1;
        }
        TestContext.Progress.WriteLine("fields per fastshimmer mode: " + string.Join(", ", modes.Select(kv => $"{kv.Key}: {kv.Value}")));
        Assert.That(modes.Keys, Is.SubsetOf(new[] { 0, 1, 2 }));
    }
}
