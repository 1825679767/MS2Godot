using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The NiMesh primitive types of every NIF (NiPrimitiveType, NiPrimitiveType.h: 0 triangles, 1 triangle strips, 2 lines,
/// 3 line strips, 4 quads, 5 points). The client draws a line mesh as D3DPT_LINELIST
/// (NiDX9Renderer::GetDX9PrimitiveFromNiMeshPrimitiveType, NiDX9Renderer.cpp:4876-4905); ModelData reads it into <see cref="ModelData.Lines"/>. No NIF of either set has
/// line strips, quads or points, so the model loader still refuses those: a new kind fails here first.
/// The line meshes are tool and editor models; two fields place one, each as the model of a portal (TwoPortalsPlaceALineModel).
/// </summary>
[DataFixture]
public class NifPrimitiveCensusTests
{
    /// <summary>Every NIF with a line mesh, with its count of line meshes (the same in both sets).</summary>
    static readonly Dictionary<string, int> LineNifs = new(StringComparer.Ordinal)
    {
        ["Resource/Library/standardmodellibrary/media/ambientlight.nif"] = 1,
        ["Resource/Library/standardmodellibrary/media/camera.nif"] = 1,
        ["Resource/Library/standardmodellibrary/media/directionallight.nif"] = 1,
        ["Resource/Library/standardmodellibrary/media/pointlight.nif"] = 1,
        ["Resource/Library/standardmodellibrary/media/spotlight.nif"] = 1,
        ["Resource/Model/Tool/ambientlight.nif"] = 1,
        ["Resource/Model/Tool/camera.nif"] = 1,
        ["Resource/Model/Tool/directionallight.nif"] = 1,
        ["Resource/Model/Tool/pointlight.nif"] = 1,
        ["Resource/Model/Tool/selectgizmo.nif"] = 3,
        ["Resource/Model/Tool/spotlight.nif"] = 1,
        ["Resource/Model/Tool/translategizmo.nif"] = 9,
        ["Resource/Model/Map/common/etc/phyxbox_proxy.nif"] = 1,
        ["Resource/Model/Map/test/phyx/whitebox_proxy.nif"] = 1,
        ["Resource/Model/Map/test/phyx/whitebox_proxy_02.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/props/spawnproxy.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_battle.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_fire.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_peace.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_sound.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_spawn.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_sun.nif"] = 1,
        ["Resource/Library/triggerslibrary/gamebryodata/generic/triggerproxy_target.nif"] = 1,
        ["Resource/Model/Tool/triggerproxy_fire.nif"] = 1,
        ["Resource/Model/Tool/triggerproxy_peace.nif"] = 1,
        ["Resource/Model/Tool/triggerproxy_sound.nif"] = 1,
        ["Resource/Model/Tool/triggerproxy_spawn.nif"] = 1,
        ["Resource/Model/Tool/triggerproxy_sun.nif"] = 1,
        ["Resource/Model/Tool/triggerproxy_target.nif"] = 1,
    };

    /// <summary>The one NIF of either set this loader cannot read, a 20.5.0.0 file (its
    /// blocks misparse here: a count read off the layout asks for an array past the supported range). The client's NiStream
    /// reads files from 10.1.0.114 on (NiStream.cpp:56), but no field places this one (TwoPortalsPlaceALineModel), so
    /// nothing of it is drawn.</summary>
    const string Unreadable = "Resource/Library/triggerslibrary/gamebryodata/generic/props/door.nif";

    [Test, GameData]
    public void EveryNifPrimitiveIsTrianglesStripsOrLines()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var root = Path.GetFullPath(dir);
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);
        var other = new List<string>();
        int nifs = 0, unreadable = 0;
        foreach (var m2d in Directory.EnumerateFiles(Path.Combine(root, "Resource"), "*.m2d", SearchOption.AllDirectories))
        {
            var archive = Path.GetRelativePath(root, m2d)[..^4].Replace('\\', '/');
            foreach (var name in packs.List(archive).Where(n => n.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
            {
                if ($"{archive}/{name}" == Unreadable)
                {
                    Assert.Catch(() => NifFile.Load(spec, packs.Read(archive, name)), Unreadable);
                    unreadable++;
                    continue;
                }
                var nif = NifFile.Load(spec, packs.Read(archive, name));
                nifs++;
                foreach (var b in nif.Blocks)
                {
                    if (b.Type != "NiMesh") continue;
                    long p = b.IntOr("Primitive Type", -1);
                    if (p == 2) lines[$"{archive}/{name}"] = lines.GetValueOrDefault($"{archive}/{name}") + 1;
                    else if (p != 0 && p != 1) other.Add($"{archive}/{name}: primitive {p}");
                }
            }
        }
        Assert.That(nifs, Is.GreaterThan(28000), "NIFs read");
        Assert.That(unreadable, Is.EqualTo(1), Unreadable);
        Assert.That(other, Is.Empty, "a primitive type the model loader refuses (line strips, quads, points)");
        Assert.That(lines, Is.EquivalentTo(LineNifs), "the NIFs with line meshes");
        foreach (var (path, count) in LineNifs)
        {
            int cut = path.StartsWith("Resource/Library/", StringComparison.Ordinal) ? "Resource/Library".Length : path.IndexOf('/', "Resource/Model/".Length);
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(path[..cut], path[(cut + 1)..])));
            Assert.That(md.Lines, Has.Count.EqualTo(count), path);
            Assert.That(md.Lines.All(m => m.Lines && m.Indices.Length > 0 && m.Indices.Length % 2 == 0), path);
            Assert.That(md.Meshes.Any(m => m.Lines), Is.False, $"{path}: a line mesh among the triangle meshes");
        }
    }

    /// <summary>The spotlight proxy as the client draws it: its translucent white shell (a triangle list, NiAlphaProperty 0x10ED
    /// blend, material alpha 0.75) and its outline, 92 black lines over 100 positions.</summary>
    [Test, GameData]
    public void SpotlightLoadsItsShellAndItsLines()
    {
        using var packs = new PackSet(DataSets.Dir());
        var md = ModelData.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read("Resource/Model/Tool", "spotlight.nif")));
        Assert.That(md.Meshes, Has.Count.EqualTo(1));
        Assert.That(md.Meshes[0].Indices, Has.Length.EqualTo(72));
        Assert.That(md.Meshes[0].AlphaBlendOn, Is.True);
        Assert.That(md.Meshes[0].MaterialAlpha, Is.EqualTo(0.75f).Within(1e-6));
        Assert.That(md.Lines, Has.Count.EqualTo(1));
        var l = md.Lines[0];
        Assert.That(l.Indices, Has.Length.EqualTo(184));
        Assert.That(l.Positions, Has.Length.EqualTo(300));
        Assert.That(l.Indices.All(i => i >= 0 && i < 100));
        Assert.That(l.Emissive, Is.EqualTo(new float[] { 0, 0, 0 }));
    }

    /// <summary>The portal plays the spotlight proxy as a field effect (OnlyOnePortalPlacesALineModel), so the effect scene
    /// carries its line mesh (EffectScene.Lines) beside its shell, on a node with no keys, billboard or culling: the effect draws
    /// it at its rest place.</summary>
    [Test, GameData]
    public void SpotlightEffectSceneKeepsItsLines()
    {
        using var packs = new PackSet(DataSets.Dir());
        var sc = EffectScene.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read("Resource/Model/Tool", "spotlight.nif")));
        Assert.That(sc.Meshes, Has.Count.EqualTo(1));
        Assert.That(sc.Lines, Has.Count.EqualTo(1));
        Assert.That(sc.Lines[0].Mesh.Indices, Has.Length.EqualTo(184));
        for (int k = sc.Lines[0].Node; k >= 0; k = sc.Nodes[k].Parent)
            Assert.That(sc.Nodes[k].Anim == null && !sc.Nodes[k].Billboard && !sc.Nodes[k].Culled && sc.Nodes[k].Vis == null, $"node {k}");
    }

    /// <summary>The sound trigger proxy, the model of the portal to 02000179 on 02000066_bf (a 20.9.0.0 NIF, so its header has
    /// no metadata, NiStream.cpp:867): its triangle box is app-culled, and its one line mesh is 140 blue segments (emissive
    /// 0 0 1, ambient 0) over 148 positions, on nodes with no keys, billboard or culling.</summary>
    [Test, GameData]
    public void SoundTriggerProxyIsOneBlueLineMesh()
    {
        using var packs = new PackSet(DataSets.Dir());
        var nif = NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read("Resource/Model/Tool", "triggerproxy_sound.nif"));
        Assert.That(nif.Version, Is.EqualTo(0x14090000u));
        var md = ModelData.Load(nif);
        Assert.That(md.Meshes, Is.Empty);
        Assert.That(md.Lines, Has.Count.EqualTo(1));
        var l = md.Lines[0];
        Assert.That(l.Indices, Has.Length.EqualTo(280));
        Assert.That(l.Positions, Has.Length.EqualTo(3 * 148));
        Assert.That(l.Emissive, Is.EqualTo(new float[] { 0, 0, 1 }));
        var sc = EffectScene.Load(nif);
        Assert.That(sc.Lines, Has.Count.EqualTo(1));
        for (int k = sc.Lines[0].Node; k >= 0; k = sc.Nodes[k].Parent)
            Assert.That(sc.Nodes[k].Anim == null && !sc.Nodes[k].Billboard && !sc.Nodes[k].Culled && sc.Nodes[k].Vis == null, $"node {k}");
    }

    /// <summary>The fields that place a model with line meshes, in both sets: two portals, each IsVisible on and played as a
    /// field effect (a portal whose model is an effect model, FieldBuilder), so their lines are drawn by the effect
    /// (EffectScene.Lines) while the portal is shown (PortalDraws). The portal to 03000014 on 02000146_bf has the spotlight
    /// proxy. The portal to 02000179 on 02000066_bf has the sound trigger proxy (a 20.9.0.0 NIF); the field's main trigger hides
    /// that portal in its first state (set_portal 1, visible 0) until its event ends, and the client draws the lines only in
    /// the load frames before that (a capture at the portal: no line draw once the field is shown).</summary>
    [Test, GameData]
    public void TwoPortalsPlaceALineModel()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var placed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")))
        {
            var field = x["xblock/".Length..^".xblock".Length];
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, field); } catch (Exception) { continue; }
            foreach (var e in map.Entities)
            {
                // the model the field draws is the NifAsset (FieldBuilder, FieldCollision.NifLlid); the editor proxies
                // (ProxyNifAsset and the like: spawn points, lights) name the tool models too, and are not drawn
                var llid = e.Get("NifAsset");
                if (llid == null || !llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                var (archive, entry) = assets.Resolve(llid);
                if (archive != null && entry != null && $"{archive}/{entry}".Replace('\\', '/') == Unreadable) placed.Add($"{field}\t{e.Name}\t{Unreadable}");
                if (archive != null && entry != null && LineNifs.ContainsKey($"{archive}/{entry}".Replace('\\', '/')))
                {
                    var md = ModelData.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(archive, entry)));
                    placed.Add($"{field}\t{e.Name}\t{archive}/{entry}\t{e.ModelName}\t{e.Bool("IsVisible", true)}\t{e.HasMixin("Portal") && e.IsEffectModel(archive, md)}");
                }
            }
        }
        Assert.That(placed, Is.EqualTo(new[]
        {
            "02000066_bf\t01_to_02000179\tResource/Model/Tool/triggerproxy_sound.nif\tPortal_memberance_A\tTrue\tTrue",
            "02000146_bf\t99_to_03000014\tResource/Model/Tool/spotlight.nif\tPortal_cube\tTrue\tTrue",
        }));
    }
}
