using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Data-free unit tests of the client's "noOutline" UserPropBuffer rule (SetHighlight @0x141b71d10 util.cpp:1383-1385,
/// FUN_141b71f20 @0x141b71f20 util.cpp:1407-1409, CollectOutlineTargets @0x1414d39a0 ms2outlinepreprocessor.cpp:237-240;
/// UserPropBuffer key DAT_143ae51b8 worldfadeoutrenderstep.cpp:274, "noOutline" needle DAT_143ae50e8 :248, ContainsNoCase).
/// Runs without game data so CI pins case-insensitivity, substring matching, extra-data key/type filtering and ancestry.
/// </summary>
public class NoOutlineTagTests
{
    static NifFile MakeSingleMeshNif(string extraType, string extraName, string extraValue)
    {
        var nif = new NifFile();
        nif.Strings.Add("");
        int nameIdx = AddString(nif, extraName);
        int valIdx = AddString(nif, extraValue);
        nif.Blocks.Add(new NifStruct
        {
            Type = "NiMesh",
            ["Flags"] = 0L,
            ["Extra Data List"] = extraType != null ? new long[] { 1 } : Array.Empty<long>(),
            ["Properties"] = Array.Empty<long>(),
        });
        if (extraType != null)
        {
            var extra = new NifStruct { Type = extraType, ["Name"] = (long)nameIdx };
            if (extraType == "NiStringExtraData") extra["String Data"] = (long)valIdx;
            nif.Blocks.Add(extra);
        }
        nif.Roots.Add(0);
        return nif;
    }

    static int AddString(NifFile nif, string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int i = nif.Strings.IndexOf(s);
        if (i >= 0) return i;
        nif.Strings.Add(s);
        return nif.Strings.Count - 1;
    }

    // root NiNode 0 -> parent NiNode 1 -> mesh NiMesh 2; sibling NiNode 3 under root 0. Tag sits on block `on`.
    static bool SubtreeHasNoOutline(int on, string extraName, string extraValue, string extraType = "NiStringExtraData")
    {
        var nif = new NifFile();
        nif.Strings.Add("");
        int nameIdx = AddString(nif, extraName);
        int valIdx = AddString(nif, extraValue);
        NifStruct Block(string type) => new()
        {
            Type = type,
            ["Flags"] = 0L,
            ["Extra Data List"] = Array.Empty<long>(),
            ["Properties"] = Array.Empty<long>(),
        };
        var b = new[] { Block("NiNode"), Block("NiNode"), Block("NiMesh"), Block("NiNode") };
        b[0]["Children"] = new long[] { 1, 3 };
        b[1]["Children"] = new long[] { 2 };
        if (on >= 0) b[on]["Extra Data List"] = new long[] { 4 };
        nif.Blocks.AddRange(b);
        var extra = new NifStruct { Type = extraType, ["Name"] = (long)nameIdx };
        if (extraType == "NiStringExtraData") extra["String Data"] = (long)valIdx;
        nif.Blocks.Add(extra);
        nif.Roots.Add(0);
        var parent = new Dictionary<int, int> { [1] = 0, [3] = 0, [2] = 1 };
        return ModelData.SubtreeTags(nif, parent, 0, 2).NoOutline;
    }

    [TestCase("noOutline")]
    [TestCase("NoOutline")]
    [TestCase("NOOUTLINE")]
    [TestCase("nooutline")]
    [TestCase("NoShadow\r\nnoOutline\r\nzMode10")]
    [TestCase("x NOOUTLINE y")]
    public void UserPropBufferContainsNoOutlineCaseInsensitive(string value)
    {
        var nif = MakeSingleMeshNif("NiStringExtraData", "UserPropBuffer", value);
        Assert.That(ModelData.TaggedNoOutline(nif, 0), Is.True, value);
    }

    [TestCase("NiStringExtraData", "OtherData", "noOutline")]
    [TestCase("NiStringExtraData", "UserPropBuffer", "NoShadow")]
    [TestCase("NiStringExtraData", "UserPropBuffer", "NoFog")]
    [TestCase("NiStringExtraData", "UserPropBuffer", "")]
    [TestCase("NiIntegerExtraData", "UserPropBuffer", "noOutline")]
    [TestCase(null, null, null)]
    public void OtherKeysTypesOrValuesStayOutlined(string extraType, string extraName, string extraValue)
    {
        var nif = MakeSingleMeshNif(extraType, extraName, extraValue);
        Assert.That(ModelData.TaggedNoOutline(nif, 0), Is.False);
    }

    [Test]
    public void SubtreeTagsInheritFromMeshParentAndRootOnly()
    {
        Assert.That(SubtreeHasNoOutline(2, "UserPropBuffer", "noOutline"), Is.True, "tag on mesh");
        Assert.That(SubtreeHasNoOutline(1, "UserPropBuffer", "NoOutline"), Is.True, "tag on parent node (mixed case)");
        Assert.That(SubtreeHasNoOutline(0, "UserPropBuffer", "NoShadow\r\nNOOUTLINE\r\nzMode10"), Is.True, "tag on grandparent/root node");
        Assert.That(SubtreeHasNoOutline(3, "UserPropBuffer", "noOutline"), Is.False, "tag on sibling branch");
        Assert.That(SubtreeHasNoOutline(1, "OtherData", "noOutline"), Is.False, "wrong extra data key on parent");
        Assert.That(SubtreeHasNoOutline(-1, "UserPropBuffer", "noOutline"), Is.False, "untagged");
    }
}

/// <summary>
/// Data tests of the client's "noOutline" UserPropBuffer subtree skip (SetHighlight @0x141b71d10 util.cpp:1383-1385,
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

    // Independent oracle over raw NIF blocks mirroring NiObjectNET::GetExtraData("UserPropBuffer") +
    // ContainsNoCase("noOutline") (FUN_141b71f20 @0x141b71f20, util.cpp:1407-1409; worldfadeoutrenderstep.cpp:248,274).
    static bool BlockHasNoOutline(NifFile nif, int block)
    {
        if (!nif.Blocks[block].Has("Extra Data List")) return false;
        foreach (var e in nif.Blocks[block].Ints("Extra Data List"))
        {
            if (e < 0 || e >= nif.Blocks.Count) continue;
            var x = nif.Blocks[(int)e];
            if (x.Type != "NiStringExtraData" || nif.Name((int)e) != "UserPropBuffer") continue;
            var s = nif.StrField(x, "String Data");
            if (s != null && s.Contains("noOutline", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static bool AncestorHasNoOutline(NifFile nif, Dictionary<int, int> parent, int block)
    {
        int root = nif.Roots.Count > 0 ? nif.Roots[0] : 0;
        for (int at = block, guard = 0; guard < 128; guard++)
        {
            if (BlockHasNoOutline(nif, at)) return true;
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
