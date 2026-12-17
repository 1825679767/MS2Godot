using System.Xml.Linq;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.Model;

/// <summary>
/// A nif's glow weight file: the .xml beside it (<c>&lt;ms2&gt;&lt;glow&gt;&lt;node name=".." weight="0..100"/&gt;</c>) scales
/// the glow map of the named objects' meshes. The loading service applies it to every nif it hands out
/// (CNifLoadingService::CloneCached @0x141556320, nifeffectparam.cpp:2280-2289, calls ApplyWeights on each clone):
/// ApplyWeights @0x141555f50 (nifeffectparam.cpp:2229-2276) takes the path minus its last three characters plus "xml", and
/// returns when the root is not a node, the file is missing or does not parse, or it has no "glow" element under its root
/// element; then for each "node" element in order with a "name" and a "weight" attribute (the element names, KMS2_DEV
/// DAT_142f2d1c8 / 1d0 / 1d8 / 1e8) it looks the name up from the root (NiNode::GetObjectByName: the object itself, then its
/// children in order, depth first, the first match) and SetWeights @0x141556810 (:2211-2225) walks it: a node passes the
/// weight to each child, any other object gets the float extra data "GlowModifier" (DAT_143ae5178) set to weight / 100
/// (FUN_141047ac0, chaoslighttransitiondata.cpp:221-233: added, or the one it has overwritten). So a later entry that reaches
/// an object again wins. MS2StandardMaterial then adds the glow map times that value in place of the whole map
/// (ms2standardmaterial.cpp:252-257 marks the descriptor, :455-456 the pixel program; HandleGlowModifier :1352-1365, picked
/// at :1545 with no material-type test), and so does every material name MS2MaterialLibrary builds as one (standard,
/// character, skin, hair, alpha boost; the chaos ones skip the glow map) and the subclasses that keep its post-light stage
/// (EffectMesh.GlowScale, EffectMesh.UsesGlowModifier). MS2ShimmerMaterial overrides only the pre-light stage
/// (ms2shimmermaterial.cpp @0x142773d60), so a shimmer mesh's offset value carries the scaled glow too.
/// 40 files of both data sets hold a "glow" element, all in the effect package; 39 are active (the wizard thunderwhip
/// one has its entries commented out). Among them Magic Armor's Sphere02 at 30, the frost nova and resurrection rings and
/// the Shield of the Archon at 60. The character, item, map and npc packages have none.
/// </summary>
public static class GlowWeights
{
    /// <summary>The extra data name the weights set (ModelMesh.ExtraFloats).</summary>
    public const string Key = "GlowModifier";

    /// <summary>The weight file of a nif entry: ApplyWeights' Truncate(length - 3) + "xml".</summary>
    public static string FileOf(string nifEntry) => nifEntry.Length < 3 ? "xml" : nifEntry[..^3] + "xml";

    /// <summary>A nif read from a package with its weight file applied, as the loading service hands it out.</summary>
    public static NifFile Load(NifSpec spec, PackSet packs, string archive, string entry)
    {
        var nif = NifFile.Load(spec, packs.Read(archive, entry));
        Apply(nif, packs, archive, entry);
        return nif;
    }

    /// <summary>Applies the weight file of <paramref name="entry"/> to <paramref name="nif"/> (<see cref="NifFile.GlowModifiers"/>),
    /// when the package has one.</summary>
    public static void Apply(NifFile nif, PackSet packs, string archive, string entry)
    {
        var file = FileOf(entry);
        if (!packs.Exists(archive, file)) return;
        Apply(nif, Parse(packs.Read(archive, file)));
    }

    /// <summary>The (name, weight) entries of a weight file in order; empty when it does not parse or has no "glow" element.</summary>
    public static List<(string Name, int Weight)> Parse(byte[] xml)
    {
        var list = new List<(string, int)>();
        XDocument doc;
        try { doc = PackXml.Parse(xml); }
        catch (System.Xml.XmlException) { return list; }   // LoadXmlFile fails: ApplyWeights returns
        var glow = doc.Root?.Element("glow");               // FirstChild("glow") of the root element
        if (glow == null) return list;
        foreach (var node in glow.Elements("node"))         // FirstChild("node"), NextSibling("node")
        {
            var name = (string)node.Attribute("name");
            var weight = (string)node.Attribute("weight");
            if (name == null || weight == null) continue;
            list.Add((name, Atoi(weight)));                 // TiXmlElement::Attribute(name, int*): atoi of the value
        }
        return list;
    }

    /// <summary>Sets <see cref="NifFile.GlowModifiers"/> from the entries, in order, as ApplyWeights does.</summary>
    public static void Apply(NifFile nif, IReadOnlyList<(string Name, int Weight)> entries)
    {
        if (entries.Count == 0 || nif.Roots.Count == 0) return;
        int root = nif.Roots[0];
        if (!ModelData.IsNode(nif.Blocks[root].Type)) return;          // DynamicCast(NiNode) of the root fails: nothing
        foreach (var (name, weight) in entries)
        {
            int found = ByName(nif, root, name);
            if (found >= 0) Set(nif, found, weight / 100f);  // (float)nWeight / 100.0f
        }
    }

    // NiNode::GetObjectByName: this object's name, then each child's lookup in order (NiAVObject::GetObjectByName for a leaf)
    static int ByName(NifFile nif, int block, string name)
    {
        if (nif.Name(block) == name) return block;
        if (!ModelData.IsNode(nif.Blocks[block].Type)) return -1;
        foreach (var c in nif.Blocks[block].Ints("Children"))
        {
            if (c < 0) continue;
            int found = ByName(nif, (int)c, name);
            if (found >= 0) return found;
        }
        return -1;
    }

    // SetWeights: a node hands the value to its children, any other object takes it
    static void Set(NifFile nif, int block, float value)
    {
        if (ModelData.IsNode(nif.Blocks[block].Type))
        {
            foreach (var c in nif.Blocks[block].Ints("Children"))
                if (c >= 0) Set(nif, (int)c, value);
            return;
        }
        (nif.GlowModifiers ??= new Dictionary<int, float>())[block] = value;
    }

    // atoi: leading white space, a sign, the digits up to the first other character; 0 for none
    static int Atoi(string s)
    {
        int i = 0, sign = 1; long v = 0;
        while (i < s.Length && (s[i] == ' ' || (s[i] >= '\t' && s[i] <= '\r'))) i++;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) { if (s[i] == '-') sign = -1; i++; }
        while (i < s.Length && s[i] >= '0' && s[i] <= '9' && v < int.MaxValue) v = v * 10 + (s[i++] - '0');
        return (int)Math.Clamp(sign * v, int.MinValue, int.MaxValue);
    }
}
