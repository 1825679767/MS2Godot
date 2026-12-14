using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The render state a mesh inherits from the scene graph: NiZBufferProperty flags, the NiStencilProperty draw mode
/// (the nearest property up the graph wins) and an NiSortAdjustNode's SORTING_OFF.</summary>
[DataFixture]
public class RenderStateTests
{
    const string Archive = "Resource/Model/Effect";

    static EffectScene Load(string entry)
    {
        var (packs, spec) = NifEnv.Open();
        return EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry)));
    }

    /// <summary>A mirrored world shows the other side in D3D9; Godot flips a mirrored instance's cull itself, so the side swaps.</summary>
    [Test]
    public void AMirroredWorldSwapsTheCulledSide()
    {
        Assert.That(new[] { FaceCull.Back, FaceCull.Front, FaceCull.None }.Select(c => c.UnderWorld(true)),
            Is.EqualTo(new[] { FaceCull.Front, FaceCull.Back, FaceCull.None }));
        Assert.That(new[] { FaceCull.Back, FaceCull.Front, FaceCull.None }.Select(c => c.UnderWorld(false)),
            Is.EqualTo(new[] { FaceCull.Back, FaceCull.Front, FaceCull.None }));
    }

    /// <summary>A mesh without properties of its own takes the defaults: z test and write with TEST_LESSEQUAL (15), DRAW_CCW_OR_BOTH.</summary>
    [Test]
    public void Defaults()
    {
        var m = new ModelMesh();
        Assert.That(m.ZFlags, Is.EqualTo(15));
        Assert.That(m.ZTest && m.ZWrite, Is.True);
        Assert.That((m.ZFlags >> 2) & 15, Is.EqualTo(3));
        Assert.That(m.DrawMode, Is.EqualTo(0));
        Assert.That(m.NoSort, Is.False);
    }

    /// <summary>The entrance arrow: the ground circle has its own z-buffer property 13 (test, no write); the chevrons under
    /// the SORTING_OFF node Dummy01 are unsorted.</summary>
    [Test]
    [GameData]
    public void EntranceArrow()
    {
        var sc = Load("bg/common/eff_com_entrance_mark.nif");
        var plane = sc.Meshes.Single(m => m.Mesh.Name == "Plane").Mesh;
        Assert.That(plane.ZFlags, Is.EqualTo(13));
        Assert.That(plane.ZTest, Is.True); Assert.That(plane.ZWrite, Is.False);
        Assert.That(plane.NoSort, Is.False);
        var chevron = sc.Meshes.Single(m => m.Mesh.Name == "ChamferBox03").Mesh;
        Assert.That(chevron.NoSort, Is.True);
        Assert.That(sc.Meshes.All(m => m.Mesh.ZTest), "every mesh tests depth");
    }

    /// <summary>The member portal: the scene root's z-buffer property is 15, but every mesh sits under a node whose own 13
    /// (test, no write) replaces it; the meshes with the stencil property 19840 draw both faces (DRAW_BOTH), the rest keep the default.</summary>
    [Test]
    [GameData]
    public void MemberPortal()
    {
        var sc = Load("bg/common/eff_com_portal_b.nif");
        Assert.That(sc.Meshes.Select(m => m.Mesh.ZFlags).Distinct(), Is.EqualTo(new[] { 13 }));
        Assert.That(sc.Meshes.Any(m => m.Mesh.DrawMode == 3), "a two-sided mesh");
        Assert.That(sc.Meshes.Any(m => m.Mesh.DrawMode == 0), "a one-sided mesh");
        Assert.That(sc.Meshes.All(m => m.Mesh.DrawMode == 0 || m.Mesh.DrawMode == 3));
    }

    /// <summary>The effect runtime draws the stencil property's draw mode (culling) only, not its stencil test: no effect NIF
    /// sets the stencil enable bit (bit 0 of the flags, NiStencilProperty.h ENABLE_MASK), so there is no test to draw.</summary>
    [Test]
    [GameData]
    public void NoEffectEnablesStencil()
    {
        var (packs, spec) = NifEnv.Open();
        int files = 0, props = 0;
        var on = new List<string>();
        foreach (var entry in packs.List(Archive).Where(e => e.EndsWith(".nif")).OrderBy(e => e, StringComparer.Ordinal))
        {
            NifFile nif;
            try { nif = NifFile.Load(spec, packs.Read(Archive, entry)); } catch { continue; }
            files++;
            foreach (var b in nif.Blocks)
            {
                if (b.Type != "NiStencilProperty") continue;
                props++;
                long flags = b.IntOr("Flags", -1);
                Assert.That(flags, Is.GreaterThanOrEqualTo(0), entry + ": the 20.1+ flags word");
                if ((flags & 1) != 0) on.Add(entry);
            }
        }
        TestContext.Progress.WriteLine($"effect NIFs {files}, stencil properties {props}");
        Assert.That(files, Is.GreaterThan(1000));
        Assert.That(props, Is.GreaterThan(0));
        Assert.That(on.Distinct(), Is.Empty);
    }

    /// <summary>A particle system inherits the culled side as a mesh does: the healing pillar's fixed-normal quads
    /// (PArray01, LOCAL_FIXED) take the default DRAW_CCW_OR_BOTH and cull their back faces, as the client's D3DCULL_CW draw
    /// of them does; an NiStencilProperty with DRAW_BOTH on the node above the system turns the culling off. The system
    /// used to keep the default whatever its parents held.</summary>
    [Test]
    [GameData]
    public void ParticleSystemsInheritTheDrawMode()
    {
        var (packs, spec) = NifEnv.Open();
        var n = NifFile.Load(spec, packs.Read(Archive, "bg/common/eff_com_recovery.nif"));
        var pillar = EffectScene.Load(n).Systems.Single(s => s.Name == "PArray01");
        Assert.That(pillar.Aligned && pillar.NormalMethod == AlignedQuad.LocalFixed, "fixed-normal quads");
        Assert.That(pillar.Material.Mesh.Cull, Is.EqualTo(FaceCull.Back));

        // the member portal's two-sided stencil property (19840, DRAW_BOTH), put on the pillar system's parent node
        var portal = NifFile.Load(spec, packs.Read(Archive, "bg/common/eff_com_portal_b.nif"));
        var both = portal.Blocks.First(b => b.Type == "NiStencilProperty" && ((b.Int("Flags") >> 10) & 3) == 3);
        int blk = pillar.Material.Mesh.Block;
        int up = Enumerable.Range(0, n.Blocks.Count).Single(i => n.Blocks[i].TryGetValue("Children", out var c) && c is long[] kids && kids.Contains(blk));
        n.Blocks.Add(both);
        n.Blocks[up]["Properties"] = n.Blocks[up].Ints("Properties").Append(n.Blocks.Count - 1).ToArray();
        var edited = EffectScene.Load(n).Systems.Single(s => s.Name == "PArray01");
        Assert.That(edited.Material.Mesh.DrawMode, Is.EqualTo(3));
        Assert.That(edited.Material.Mesh.Cull, Is.EqualTo(FaceCull.None));
    }

    /// <summary>The jump dust: a mesh-particle system's masters are held by no node, and each particle draws a clone that
    /// takes the system's property state under its own (NiPSMeshParticleSystem.cpp:270). The dust cylinders have no z-buffer
    /// property of their own, so they take the system's parent node's 13 (test, no write), not the scene root's 15: the
    /// client draws them with ZWRITEENABLE FALSE, so glass drawn after them still shows through the dust.</summary>
    [Test]
    [GameData]
    public void MeshParticleMastersTakeTheSystemsZBuffer()
    {
        var (packs, spec) = NifEnv.Open();
        foreach (var file in new[] { "eff_jump_default.nif", "eff_jump_water.nif" })
        {
            string entry = packs.List(Archive).Single(e => e.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase));
            var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry)));
            var systems = sc.Systems.Where(s => s.MeshParticles).ToList();
            Assert.That(systems, Is.Not.Empty, file);
            foreach (var s in systems)
            {
                var masters = s.MasterMeshes.SelectMany(g => g).Select(i => sc.Meshes[i].Mesh).ToList();
                Assert.That(masters, Is.Not.Empty, file);
                Assert.That(s.Material.Mesh.ZFlags, Is.EqualTo(13), file);
                foreach (var m in masters)
                {
                    Assert.That(m.ZFlags, Is.EqualTo(13), $"{file} {m.Name}");
                    Assert.That(m.ZTest && !m.ZWrite, $"{file} {m.Name}: tests depth, writes none");
                }
            }
        }
    }

    /// <summary>The same property state gives a master's clones the system's NiAlphaProperty and NiVertexColorProperty when the
    /// master has none of its own (NiPSMeshParticleSystem.cpp:270): tomb_hourglass_a01's idle effect master "Editable Mesh" has
    /// no alpha property, its NiPSMeshParticleSystem has 4333 (blend SRCALPHA/INVSRCALPHA), so the client blends the clones.
    /// The mafia ball's master takes the system's NiVertexColorProperty 0 (LIGHTING_E), on both data sets.</summary>
    [Test]
    [GameData]
    public void MeshParticleMastersTakeTheSystemsAlphaAndVertexColor()
    {
        var (packs, spec) = NifEnv.Open();
        var tomb = Masters(packs, spec, "tomb_hourglass_a01_idleeffect.nif").Where(m => m.Name.StartsWith("Editable Mesh")).ToList();
        var mafia = Masters(packs, spec, "eff_mafiastarweapon_attack_01_a_balldestroy_01.nif").Where(m => m.Name.StartsWith("Editable Mesh")).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(tomb, Is.Not.Empty);
            foreach (var m in tomb)
            {
                Assert.That(m.AlphaFlags, Is.EqualTo(4333), $"tomb {m.Name}");
                Assert.That(m.AlphaBlendOn, $"tomb {m.Name}: blended");
            }
            Assert.That(mafia, Is.Not.Empty);
            foreach (var m in mafia) Assert.That(m.VertexColorFlags, Is.EqualTo(0), $"mafia {m.Name}");
        });
    }

    /// <summary>The KMS set's flying maple master "Editable Poly#255" likewise takes its system's NiAlphaProperty 4333
    /// (NiPSMeshParticleSystem.cpp:270). The mount is KMS data only.</summary>
    [Test]
    [GameData]
    public void FlyingMapleMasterTakesTheSystemsAlpha()
    {
        if (DataSets.Name != "kms") Assert.Ignore("the flying maple mount is KMS data");
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the flying maple mount is KMS data");
        var (packs, spec) = NifEnv.Open();
        var maple = Masters(packs, spec, "40410023_f_flyingmaple_idle.nif").Where(m => m.Name.StartsWith("Editable Poly#255")).ToList();
        Assert.That(maple, Has.Count.EqualTo(1));
        foreach (var m in maple) Assert.That(m.AlphaFlags, Is.EqualTo(4333), $"maple {m.Name}");
    }

    /// <summary>The meshes of every mesh particle system's masters in an effect nif.</summary>
    static List<ModelMesh> Masters(PackSet packs, NifSpec spec, string file)
    {
        string entry = packs.List(Archive).Single(e => e.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase));
        var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry)));
        var list = sc.Systems.Where(s => s.MeshParticles).SelectMany(s => s.MasterMeshes.SelectMany(g => g)).Select(i => sc.Meshes[i].Mesh).ToList();
        foreach (var m in list) TestContext.Out.WriteLine($"{DataSets.Name} {file} {m.Name} alpha {m.AlphaFlags} vc {m.VertexColorFlags}");
        return list;
    }

    /// <summary>Every effect particle system's culled side is the draw mode of the nearest NiStencilProperty on it or above it
    /// (the default DRAW_CCW_OR_BOTH without one), as for meshes, on both data sets. The census: no system has one, so every system culls its
    /// back faces; the fixed-normal and per-particle-normal quads are the ones that can show their back.</summary>
    [Test, GameData]
    public void EverySystemCullsAsItsInheritedDrawMode()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        int files = 0, systems = 0, skipped = 0;
        var census = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (var entry in packs.List(Archive).Where(e => e.EndsWith(".nif")).OrderBy(e => e, StringComparer.Ordinal))
        {
            NifFile nif; EffectScene sc;
            try { nif = NifFile.Load(spec, packs.Read(Archive, entry)); sc = EffectScene.Load(nif); } catch { skipped++; continue; }
            files++;
            var B = nif.Blocks;
            var parent = new Dictionary<int, int>();
            for (int i = 0; i < B.Count; i++)
                if (B[i].TryGetValue("Children", out var c) && c is long[] kids)
                    foreach (var k in kids) if (k >= 0) parent[(int)k] = i;
            foreach (var d in sc.Systems)
            {
                systems++;
                int want = 0;
                for (int b = d.Material.Mesh.Block, guard = 0; b >= 0 && guard < 256; b = parent.TryGetValue(b, out int u) ? u : -1, guard++)
                {
                    var st = B[b].Ints("Properties").Where(p => p >= 0 && B[(int)p].Type == "NiStencilProperty").Select(p => (int)p).ToList();
                    if (st.Count > 0) { want = ((int)B[st[^1]].Int("Flags") >> 10) & 3; break; }
                }
                if (d.Material.Mesh.DrawMode != want) bad.Add($"{entry} {d.Name}: draw mode {d.Material.Mesh.DrawMode}, inherited {want}");
                string gen = !d.Aligned ? "facing" : d.NormalMethod == AlignedQuad.Camera ? "aligned camera normal" : $"aligned normal method {d.NormalMethod}";
                string key = $"{d.Material.Mesh.Cull} {gen}";
                census[key] = census.GetValueOrDefault(key) + 1;
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: effect NIFs {files} ({skipped} unreadable), particle systems {systems}");
        foreach (var (k, v) in census) TestContext.Progress.WriteLine($"  {v,6} {k}");
        Assert.That(files, Is.GreaterThan(1000));
        Assert.That(systems, Is.GreaterThan(10000));
        Assert.That(bad, Is.Empty);
    }

    /// <summary>The faces culled per draw mode, as NiDX9RenderState maps it with left-handed culling off
    /// (NiDX9RenderState.cpp:380-389): DRAW_CCW_OR_BOTH and DRAW_CCW the back faces, DRAW_CW the front faces, DRAW_BOTH none.</summary>
    [Test]
    public void CullFollowsDrawMode()
    {
        Assert.That(new[] { 0, 1, 2, 3 }.Select(d => new ModelMesh { DrawMode = d }.Cull),
            Is.EqualTo(new[] { FaceCull.Back, FaceCull.Back, FaceCull.Front, FaceCull.None }));
    }

    /// <summary>Field meshes carry the stencil draw mode too: the cubric fence (alpha-tested bars) and the town square's floor
    /// pattern draw both faces; the floor lamp keeps its post one-sided and only its light cones two-sided.</summary>
    [Test]
    [GameData]
    public void FieldMeshesDrawBothFaces()
    {
        var (packs, spec) = NifEnv.Open();
        ModelData Map(string file) => ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Map",
            packs.List("Resource/Model/Map").Single(n => n.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)))));
        var fence = Map("ke_fi_cubric_fence_a02.nif").Meshes.Single();
        Assert.That(fence.Cull, Is.EqualTo(FaceCull.None));
        Assert.That(fence.AlphaTestOn, Is.True);
        Assert.That(Map("tr_floor_pattern_b01.nif").Meshes.Single().Cull, Is.EqualTo(FaceCull.None));
        var lamp = Map("co_fi_prop_light_b01.nif").Meshes;
        Assert.That(lamp.Where(m => m.Cull == FaceCull.None).Select(m => m.FileName).OrderBy(n => n), Is.EqualTo(new[] { "Cone01", "Cone02" }));
        Assert.That(lamp.Count(m => m.Cull == FaceCull.Back), Is.EqualTo(1));
    }
    /// <summary>The taxi booth's glass tests GREATER against threshold 0 (NiAlphaProperty flags 0x12ED): the D3D11 renderer passes
    /// the reference as threshold / 255 (D3D11ShaderConstantMap.cpp:3690-3700) and clips at or below it for TEST_GREATER (:3660-3663),
    /// so a faint pixel stays. A zero threshold used to fall back to a 0.5 reference, which cut the glass to its glare's centre.</summary>
    [Test]
    [GameData]
    public void GlassTestsGreaterThanZero()
    {
        var (packs, spec) = NifEnv.Open();
        var booth = ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Map",
            packs.List("Resource/Model/Map").Single(n => n.EndsWith("/co_fi_struc_station_a01.nif", StringComparison.OrdinalIgnoreCase)))));
        var glass = booth.Meshes.Single(m => m.Textures.GetValueOrDefault("base", "").Contains("glass_a01", StringComparison.OrdinalIgnoreCase));
        Assert.That(glass.AlphaFlags, Is.EqualTo(0x12ED));
        Assert.That(glass.AlphaTestFunc, Is.EqualTo(4));
        Assert.That(glass.AlphaTestRef, Is.EqualTo(0f));
        Assert.That(glass.AlphaTestKeeps(0.25f, glass.AlphaTestRef), Is.True);
        Assert.That(glass.AlphaTestKeeps(0f, glass.AlphaTestRef), Is.False);
    }

    /// <summary>Each test function's clip sides, as SCM_DEF_ALPHA_TEST_FUNC fills them (D3D11ShaderConstantMap.cpp:3630-3687).
    /// A mesh without the test flag is not tested (NiStandardMaterialDescriptor.cpp:665-672): reference 0 and no clip side
    /// (D3D11ShaderConstantMap.cpp:3647,3692), so every alpha stays. TEST_ALWAYS tests nothing either.</summary>
    [Test]
    public void AlphaTestFunctionsClip()
    {
        bool[] Keeps(int func) => new[] { 0.25f, 0.5f, 0.75f }.Select(a => new ModelMesh { AlphaFlags = 0x200 | func << 10, AlphaThreshold = 0 }.AlphaTestKeeps(a, 0.5f)).ToArray();
        Assert.That(Enumerable.Range(0, 8).Select(Keeps), Is.EqualTo(new[]
        {
            new[] { true, true, true }, new[] { true, false, false }, new[] { false, true, false }, new[] { true, true, false },
            new[] { false, false, true }, new[] { true, false, true }, new[] { false, true, true }, new[] { false, false, false },
        }));
        var untested = new ModelMesh { AlphaFlags = 0x0ED, AlphaThreshold = 128 };
        Assert.That((untested.AlphaTests, untested.AlphaTestRef), Is.EqualTo((false, 0f)));
        Assert.That(new[] { 0f, 0.25f, 0.75f }.Select(a => untested.AlphaTestKeeps(a, untested.AlphaTestRef)), Is.All.True);
        Assert.That(new ModelMesh { AlphaFlags = 0x200 }.AlphaTests, Is.False);   // TEST_ALWAYS
        Assert.That(new ModelMesh { AlphaFlags = 0x200 | 4 << 10 }.AlphaTests, Is.True);
    }

    /// <summary>Blended NPC and item meshes whose NiAlphaProperty has the test flag clear (flags 0x100D, 0x10ED): the client never
    /// alpha-tests them (NiStandardMaterialDescriptor.cpp:665-672), so their faint pixels are drawn and blended. The port used to
    /// cut them below 0.5. A field decal with the flag set still tests, the same in its glow pass.</summary>
    [Test]
    [GameData]
    public void UntestedBlendedMeshesKeepTheirFaintPixels()
    {
        var (packs, spec) = NifEnv.Open();
        ModelData Load(string dir, string file) => ModelData.Load(NifFile.Load(spec, packs.Read(dir,
            packs.List(dir).Single(n => n.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)))));
        // GMS2 does not ship item 11020395; Resource/Model/Item 1/13/11300195_c_bigbomb_e.nif carries the same
        // untested additive-blended NiAlphaProperty (flags 0x100D on Object01 and Plane).
        var itemFile = RcGap.IsKr(packs) ? "11020395_m_fhwinter01.nif" : "11300195_c_bigbomb_e.nif";
        foreach (var (dir, file) in new[] { ("Resource/Model/Npc", "21430201_m_bluelapenta.nif"), ("Resource/Model/Item", itemFile) })
        {
            var blended = Load(dir, file).Meshes.Where(m => m.AlphaFlags >= 0 && !m.AlphaTestOn).ToList();
            Assert.That(blended, Is.Not.Empty, file);
            foreach (var m in blended)
            {
                Assert.That(m.AlphaBlendOn, Is.True, $"{file} {m.Name}");
                Assert.That(m.AlphaTests, Is.False, $"{file} {m.Name}");
                Assert.That(m.AlphaTestKeeps(0.25f, m.AlphaTestRef), Is.True, $"{file} {m.Name}");
            }
        }
        var decal = Load("Resource/Model/Map", "ca_fi_decal_gap_a01.nif").Meshes.Where(m => m.Textures.ContainsKey("glow")).ToList();
        Assert.That(decal, Is.Not.Empty);
        Assert.That(decal.All(m => m.AlphaTests), Is.True);
    }
}
