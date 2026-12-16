using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The client's "noOutline" UserPropBuffer subtree skip (SetHighlight @0x141b71d10 util.cpp:1383-1385,
/// FUN_141b71f20 @0x141b71f20 util.cpp:1407-1409, CollectOutlineTargets @0x1414d39a0 ms2outlinepreprocessor.cpp:237-240):
/// any node whose UserPropBuffer extra data contains "noOutline" (case-insensitive) excludes its whole subtree from the
/// outline pass. GitHub issue #176: the Dance Dance Stop floor light (ke_in_funct_light_a02.nif) has an opaque puck
/// (ke_in_prop_light_A02, outlined) and a 10-sided transparent glow disc (Editable Poly under Cone03, tagged "noOutline",
/// scaled 5.403x in ke_in_funct_light_A02_on).
/// </summary>
[DataFixture]
public class InteractNoOutlineTests
{
    const string MapArchive = "Resource/Model/Map";

    static Dictionary<int, int> Parents(NifFile nif)
    {
        var parent = new Dictionary<int, int>();
        for (int i = 0; i < nif.Blocks.Count; i++)
        {
            if (!nif.Blocks[i].Has("Children")) continue;
            foreach (var c in nif.Blocks[i].Ints("Children"))
                if (c >= 0 && c < nif.Blocks.Count) parent[(int)c] = i;
        }
        return parent;
    }

    static bool AncestorHasNoOutline(NifFile nif, Dictionary<int, int> parent, int block)
    {
        int root = nif.Roots.Count > 0 ? nif.Roots[0] : 0;
        for (int at = block, guard = 0; guard < 128; guard++)
        {
            if (ModelData.TaggedNoOutline(nif, at)) return true;
            if (at == root || !parent.TryGetValue(at, out at)) break;
        }
        return false;
    }

    /// <summary>Dance Dance Stop floor light: the puck is outlined, the Cone03 glow disc carries noOutline and scales 5.4x when lit.</summary>
    [Test]
    [GameData]
    public void DanceDanceStopLightGlowIsNoOutline()
    {
        var (packs, spec) = NifEnv.Open();
        const string kfmEntry = "kerningcity/indoor/ke_in_funct_light_a02/ke_in_funct_light_a02.kfm";
        var kfm = KfmFile.Load(packs.Read(MapArchive, kfmEntry));
        var nifEntry = KfmFile.Resolve(kfmEntry, kfm.Nif);
        var nif = NifFile.Load(spec, packs.Read(MapArchive, nifEntry));
        var md = ModelData.Load(nif);

        var puck = md.Meshes.Single(m => m.Name == "ke_in_prop_light_A02");
        var glow = md.Meshes.Single(m => m.Name == "Editable Poly");
        Assert.That(puck.NoOutline, Is.False, "the ground puck must stay outlined");
        Assert.That(glow.NoOutline, Is.True, "the Cone03 glow disc is in a noOutline subtree");

        var onSeq = kfm.Sequences.Single(s => s.Name == "ke_in_funct_light_A02_on");
        var onKf = KfAnimation.Load(NifFile.Load(spec, packs.Read(MapArchive, KfmFile.Resolve(kfmEntry, onSeq.KfPath))), onSeq.Name);
        Assert.That(onKf.Channels.TryGetValue("Cone03", out var cone), Is.True, "ke_in_funct_light_A02_on drives Cone03");
        Assert.That(cone.S, Is.Not.Null);
        Assert.That(cone.S(0), Is.GreaterThan(5.0), "Cone03 scales up ~5.4x when lit");
    }

    /// <summary>All three Dance Dance Stop maps: every interactable actor's noOutline meshes match its NIF UserPropBuffer subtrees.</summary>
    [Test]
    [GameData]
    public void DanceDanceStopMapsInteractModelsMatchNoOutlineSubtrees()
    {
        var (packs, spec) = NifEnv.Open();
        var assets = AssetIndex.For(packs);
        var flats = new FlatLibrary(packs);
        var checkedNifs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int lights = 0, noOutlineMeshes = 0;

        foreach (var xblock in new[] { "61000008_me", "61000022_me", "84000007_wd" })
        {
            var map = FieldMap.Load(packs, flats, xblock);
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2InteractActor")) continue;
                var (arch, entry) = assets.Resolve(e.Get("KfmAsset"));
                if (string.IsNullOrEmpty(arch) || string.IsNullOrEmpty(entry)) continue;
                if (entry.Contains("ke_in_funct_light_a02", StringComparison.OrdinalIgnoreCase)) lights++;
                if (!checkedNifs.Add(arch + "/" + entry)) continue;

                var kfm = KfmFile.Load(packs.Read(arch, entry));
                var nifEntry = KfmFile.Resolve(entry, kfm.Nif);
                var nif = NifFile.Load(spec, packs.Read(arch, nifEntry));
                var md = ModelData.Load(nif);
                var parent = Parents(nif);
                foreach (var m in md.Meshes)
                {
                    bool want = AncestorHasNoOutline(nif, parent, m.Block);
                    if (m.NoOutline) noOutlineMeshes++;
                    Assert.That(m.NoOutline, Is.EqualTo(want), $"{nifEntry} {m.Name}");
                }
            }
        }

        Assert.That(lights, Is.EqualTo(278 * 3), "278 floor lights in each of the three Dance Dance Stop maps");
        Assert.That(checkedNifs.Count, Is.GreaterThanOrEqualTo(4), "floor light plus Christmas Dance Dance Stop star lamps and bell");
        Assert.That(noOutlineMeshes, Is.GreaterThanOrEqualTo(5), "light glow disc plus star lamp glow planes");
    }

    /// <summary>Whole-list sweep of every map model NIF: ModelMesh.NoOutline matches UserPropBuffer "noOutline" on the mesh or any ancestor.</summary>
    [Test]
    [GameData]
    public void EveryMapModelNoOutlineMatchesUserPropSubtree()
    {
        var (packs, spec) = NifEnv.Open();
        int nifs = 0, tagged = 0;
        var bad = new List<string>();
        foreach (var entry in packs.List(MapArchive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
        {
            NifFile nif; ModelData md;
            try { nif = NifFile.Load(spec, packs.Read(MapArchive, entry)); md = ModelData.Load(nif); }
            catch (Exception) { continue; }
            nifs++;
            var parent = Parents(nif);
            foreach (var m in md.Meshes)
            {
                bool want = AncestorHasNoOutline(nif, parent, m.Block);
                if (m.NoOutline) tagged++;
                if (m.NoOutline != want && bad.Count < 20) bad.Add($"{entry} {m.Name}: NoOutline {m.NoOutline}, subtree {want}");
            }
        }
        TestContext.Progress.WriteLine($"map nifs {nifs}, noOutline meshes {tagged}");
        Assert.That(nifs, Is.GreaterThan(1000));
        Assert.That(tagged, Is.GreaterThan(50));
        Assert.That(bad, Is.Empty);
    }
}
