using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// An effect's flipbook controllers each replace the texture of one map of their texturing property: the fixed map at
/// "Texture Slot", or the shader map at "Texture Slot" minus 1024; a property without that map is left as it is
/// (NiFlipController::UpdateValue, NiFlipController.cpp:167-210). EffectScene keeps the map key (FlipAnim.Slot,
/// EffectScene.FlipSlot), and the texture transform controllers on a particle system's maps are kept on its material
/// (EffectMesh.Uv) as a mesh's.
/// </summary>
[DataFixture]
public class EffectFlipSlotCensusTests
{
    const string Archive = "Resource/Model/Effect";

    /// <summary>The assassin spread star cast's Plane13 flips its decal map, not its base map.</summary>
    [Test, GameData]
    public void SpreadStarCastPlaneFlipsItsDecalMap()
    {
        var (packs, spec) = NifEnv.Open();
        var entry = packs.List(Archive).Single(e => e.EndsWith("eff_assassin_spreadstar_cast_01_a.nif", StringComparison.OrdinalIgnoreCase));
        var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry)));
        var plane = sc.Meshes.Single(m => m.Mesh.Name == "Plane13");
        Assert.That(plane.Flips.Select(f => f.Slot), Is.EqualTo(new[] { "decal0" }));
        Assert.That(plane.Mesh.Maps.ContainsKey("decal0"));
        Assert.That(plane.Flips[0].Sources, Has.Length.GreaterThan(1));
        Assert.That(plane.Flips[0].Sources, Has.None.EqualTo(plane.Mesh.Maps["base"].File), "the base map is not one of the frames");
    }

    /// <summary>Every flip controller's "Texture Slot" in the effect files (all, and the skill cast effects: CH/Skill,
    /// "_cast" in the name), and per mesh / particle system material the map key it animates: one the effect shaders draw
    /// (the standard mesh and quad shaders: base, glow, detail, dark, decal0; an _HO technique: base, detail, normal, glow
    /// with the glow form, gloss with the dissolve form), one they do not draw (listed by key), or none (the property has no map at that slot). Also the
    /// particle systems with a texture transform controller, by map key.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void FlipSlotCensus(string env)
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var count = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Add(bool cast, string k)
        {
            count["all " + k] = count.GetValueOrDefault("all " + k) + 1;
            if (cast) count["cast " + k] = count.GetValueOrDefault("cast " + k) + 1;
        }
        int nifs = 0;
        var notDrawn = new List<string>();
        foreach (var entry in packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
        {
            NifFile n; EffectScene sc;
            try { n = NifFile.Load(spec, packs.Read(Archive, entry)); sc = EffectScene.Load(n); }
            catch (Exception) { continue; }
            nifs++;
            bool cast = entry.StartsWith("ch/skill/", StringComparison.OrdinalIgnoreCase) && entry.Contains("_cast", StringComparison.OrdinalIgnoreCase);
            foreach (var b in n.Blocks)
                if (b.Type == "NiFlipController") Add(cast, $"controller slot {b.IntOr("Texture Slot", 0)}");
            foreach (var s in sc.UnmappedFlipSlots) Add(cast, $"flip no map at slot {s}");
            foreach (var (kind, em) in sc.Meshes.Select(m => ("mesh", m)).Concat(sc.Systems.Where(s => s.Material?.Mesh != null).Select(s => ("system", s.Material))))
            {
                var k = (em.Ho != null ? "ho " : "") + kind;
                foreach (var f in em.Flips)
                {
                    bool drawn = em.DrawsMap(f.Slot);
                    Add(cast, $"flip {k} {f.Slot} {(drawn ? "drawn" : "not drawn")}");
                    if (!drawn) notDrawn.Add($"{entry} {em.Mesh.Name} {k} {f.Slot}{(em.Ho != null ? " " + em.Ho.Name : "")}");
                }
                if (kind == "system")
                    foreach (var slot in em.Uv.Select(u => u.Slot).Distinct()) Add(cast, $"uv {k} {slot}");
            }
        }
        TestContext.Out.WriteLine($"{env}: {nifs} effect nifs read");
        foreach (var (k, v) in count) TestContext.Out.WriteLine($"{env}: {k}: {v}");
        foreach (var x in notDrawn) TestContext.Out.WriteLine($"{env}: flip on a map not drawn: {x}");
        // the flips on a map the shaders do not draw, pinned: a change that routes one of these maps, or leaves another map
        // out, changes this list (the same in the restore and the GMS2 data)
        Assert.That(notDrawn, Is.EqualTo(new[]
        {
            "ch/skill/runeblader/eff_runeblader_gateofblade_thunder_cast_06.nif PArray06 ho system glow EffectUVDistortionMaskParticle_HO",
            "ch/skill/runeblader/eff_runeblader_runetrigger_thunder_cast_01.nif PolyMesh ho mesh gloss EffectUVDistortionMaskGlowWrap_HO",
            "item/dropicon/eff_drop_activeskill.nif PolyMesh#68 mesh normal",
            "item/dropicon/eff_drop_activeskill.nif PolyMesh#68 mesh bump",
            "item/dropicon/eff_drop_passiveskill.nif PolyMesh#68 mesh normal",
            "item/dropicon/eff_drop_passiveskill.nif PolyMesh#68 mesh bump",
        }), "flips on a map not drawn");
        Assert.That(count.GetValueOrDefault("cast flip mesh decal0 drawn"), Is.GreaterThan(0), "the cast effects' decal flipbooks");
        Assert.That(count.Keys.Where(k => k.StartsWith("all uv system ", StringComparison.Ordinal)), Is.Not.Empty, "the particle systems' uv controllers");
    }

    /// <summary>Every flip's controller state and static map over all effect files: the inactive ones by map key (they keep the
    /// static texture: FlipAnim.Frame is -1 at every time), and the ones whose static map file is not in the data while a frame is
    /// (the map still draws: UpdateValue sets the frame on any map the property has, NiFlipController.cpp:181-204).</summary>
    [Test, GameData]
    public void FlipStateCensus()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        bool Has(string f) => f != null && (packs.FindByFileName(Archive, f) != null || packs.FindByFileName(Archive, Path.ChangeExtension(f, ".dds")) != null);
        var count = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var lines = new List<string>();
        var subUv = new List<string>();
        void Add(string k) => count[k] = count.GetValueOrDefault(k) + 1;
        foreach (var entry in packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
        {
            EffectScene sc;
            try { sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry))); }
            catch (Exception) { continue; }
            foreach (var sys in sc.Systems.Where(s => s.Material?.Mesh != null && new AlignedQuad.TexAnim(s).On))
            {
                // a flipbook under a sub-UV atlas would stack: the flip replaces the map, the quad's cell picks the part of it
                bool flip = sys.Material.Flips.Count > 0;
                Add(flip ? "system sub-uv with a flip" : "system sub-uv");
                if (flip) subUv.Add($"{entry} {sys.Material.Mesh.Name} {sys.FramesAcross}x{sys.FramesDown} flips {string.Join(",", sys.Material.Flips.Select(f => f.Slot + (f.Ctl.Active ? "" : " inactive")))}");
            }
            foreach (var (kind, em) in sc.Meshes.Select(m => ("mesh", m)).Concat(sc.Systems.Where(s => s.Material?.Mesh != null).Select(s => ("system", s.Material))))
                foreach (var f in em.Flips)
                {
                    var k = (em.Ho != null ? "ho " : "") + kind;
                    bool off = !f.Ctl.Active;
                    if (off)
                    {
                        Add($"inactive {k} {f.Slot}");
                        Assert.That(Enumerable.Range(0, 40).All(i => f.Frame(i * 0.37, false) == -1), "an inactive flip never updates");
                        Assert.That(Enumerable.Range(0, 40).All(i => f.Frame(i * 0.37, true) >= 0), "a started one does");
                    }
                    else Assert.That(Enumerable.Range(0, 40).All(i => f.Frame(i * 0.37, false) >= 0 && f.Frame(i * 0.37, false) < f.Sources.Length), "an active flip stays in its sources");
                    string stat = em.Mesh.Maps.TryGetValue(f.Slot, out var map) ? map.File : null;
                    if (!Has(stat) && f.Sources.Any(Has))
                    {
                        Add($"static missing {k} {f.Slot}");
                        lines.Add($"{entry} {em.Mesh.Name} {k} {f.Slot} static {stat ?? "(none)"}");
                    }
                }
        }
        foreach (var (k, v) in count) TestContext.Out.WriteLine($"{DataSets.Var}: {k}: {v}");
        foreach (var x in lines) TestContext.Out.WriteLine($"{DataSets.Var}: {x}");
        foreach (var x in subUv) TestContext.Out.WriteLine($"{DataSets.Var}: sub-uv + flip: {x}");
        // the only systems with both a sub-UV atlas and a flipbook (a detail map's, none on the base map; the same in both data
        // sets): the quad shader samples every map at the atlas cell's coordinate, as the client's one texture coordinate set
        Assert.That(subUv, Is.EqualTo(new[]
        {
            "item/specialskin/darkfantasy/eff_darkfantasy_walk.nif SuperSpray001 2x2 flips detail",
            "item/specialskin/darkfantasy/eff_darkfantasy_walk.nif SuperSpray002 2x2 flips detail",
        }), "systems with a sub-UV atlas and a flipbook");
        Assert.That(count.GetValueOrDefault("system sub-uv"), Is.GreaterThan(0), "sub-UV systems are counted");
        // pinned: the inactive flips by kind and map (the restore data has 2 inactive system base flips, the 2021 GMS2 data 10, the later build 8); the
        // data set is told by its locale, not by the variable that named it (a run may point MS2_DATA at the GMS2 data)
        bool gms2 = Ms2.Ui.LobbyFeatures.LocaleOf(packs) == "NA";
        // the later GMS2 build (Steam depot) is the GMS2 set with 15205 effect xmls (14780 in the 2021 set); it has 8 inactive system base flips
        bool laterBuild = gms2 && packs.List("Xml").Count(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)) == 15205;
        var inactive = new Dictionary<string, int>
        {
            ["inactive mesh base"] = 18, ["inactive mesh detail"] = 1, ["inactive mesh glow"] = 8,
            ["inactive system base"] = gms2 ? (laterBuild ? 8 : 10) : 2,
        };
        Assert.That(count.Where(kv => kv.Key.StartsWith("inactive ", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value), Is.EqualTo(inactive), "inactive flips");
        // pinned: the flips whose static map file is missing while a frame is there (both on a standard mesh's detail map)
        Assert.That(lines, Is.EqualTo(new[]
        {
            "ch/skill/assassin/eff_assassin_grindstar_cast_01_a.nif Editable Mesh mesh detail static 29.dds",
            "npc/skill/sandstonegiant/eff_sandstonebiggiant_physicaldefenceup_keep.nif Cylinder01 mesh detail static 00.dds",
        }), "flips with a static map missing");
    }
}
