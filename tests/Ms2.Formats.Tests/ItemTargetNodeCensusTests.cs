using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Whole-list census of the item model assets' target nodes (targetnode, and attachnode, the hand node of a weapon) against
/// the male and female bodies, on each data set. CEquipModel::CreateAttachNode (@0x141202ea0, equipmodel.cpp:1165-1213)
/// finds the node with GetObjectByName on the actor's root, which matches the root's own name first: a target is a body
/// bone, a body mesh or the body's root ("Scene Root"). The port hangs a root target on the body skeleton's own frame
/// (EquipApplier.IsBodyRoot), which needs the bodies' root at identity; the weapon rig moves bone attachments only, so a
/// weapon on the root must have the root as its hand node too. The orbs (156) were the weapons hung on Bip01 Head before.
/// </summary>
[DataFixture]
public class ItemTargetNodeCensusTests
{
    [Test, GameData]
    public void WeaponTargetsAreBonesOrTheRoot()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        ModelData Body(string entry) => ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Character", entry)));
        var bodies = new[] { Body("male/m_body.nif"), Body("female/f_body.nif") };
        foreach (var b in bodies)
        {
            Assert.That(b.RootName, Is.EqualTo("Scene Root"));
            Assert.That(b.RootLocal.T.X == 0 && b.RootLocal.T.Y == 0 && b.RootLocal.T.Z == 0 && b.RootLocal.S == 1
                && b.RootLocal.R.SequenceEqual(Xform.Identity.R), Is.True, "body root not at identity");
        }
        string Kind(ModelData b, string n)
        {
            if (string.IsNullOrEmpty(n)) return "unset";
            if (b.Bones.Any(x => (x.FileName ?? x.Name) == n)) return "bone";
            if (b.RootName == n) return "root";
            if (b.Meshes.Any(x => x.FileName == n && x.ParentBone >= 0)) return "mesh";
            return "none";
        }
        var bad = new List<string>();
        var rootTargets = new SortedSet<string>(StringComparer.Ordinal);
        // a target no body node takes (EquipApplier.TargetMissed: the client makes no attach node) on an asset with a rigid mesh,
        // which would then be dropped; the misses of the data are all-skinned assets, drawn on the body's bones, the target unused
        var missed = new SortedSet<string>(StringComparer.Ordinal);
        int skinnedMisses = 0;
        const string itemDir = "Data/Resource/Model/Item/";
        bool RigidMesh(string name) => name == null || !name.StartsWith(itemDir, StringComparison.OrdinalIgnoreCase)
            || ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Item", name[itemDir.Length..]))).Meshes.Any(m => !m.Skinned);
        int weapons = 0, rootWeapons = 0;
        for (int prefix = 100; prefix < 1000; prefix++)
        {
            string entry = $"itemmodel/{prefix}.xml";
            var x = packs.Exists("Xml", entry) ? PackXml.Parse(packs.Read("Xml", entry)) : PerFileTable.ItemModels(packs, prefix);
            foreach (var im in x?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            foreach (var slot in im.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
            foreach (var a in slot.Elements("asset"))
            {
                string slotName = slot.Attribute("name")?.Value ?? "";
                string t = (string)a.Attribute("targetnode"), h = (string)a.Attribute("attachnode");
                if (t == bodies[0].RootName && (string)a.Attribute("replace") != "1") rootTargets.Add($"{prefix}:{slotName}");
                if ((string)a.Attribute("replace") != "1" && !string.IsNullOrEmpty(t) && t != "none" && bodies.Any(b => Kind(b, t) == "none"))
                {
                    if (RigidMesh((string)a.Attribute("name"))) missed.Add($"{prefix}:{slotName} {im.Attribute("id")?.Value} t={t}");
                    else skinnedMisses++;
                }
                if (slotName is not ("RH" or "LH")) continue;
                weapons++;
                foreach (var b in bodies)
                {
                    string tk = Kind(b, t), hk = Kind(b, h);
                    if (tk is not ("bone" or "root") || hk is not ("bone" or "root" or "unset") || (tk == "root") != (hk == "root"))
                        bad.Add($"{im.Attribute("id")?.Value} {slotName} t={t}:{tk} h={h}:{hk}");
                    if (b == bodies[0] && tk == "root") rootWeapons++;
                }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {weapons} weapon assets, {rootWeapons} on the body root; root targets {string.Join(" ", rootTargets)}");
        Assert.That(bad, Is.Empty);
        TestContext.Out.WriteLine($"{DataSets.Var}: {skinnedMisses} all-skinned assets aimed at no body node");
        Assert.That(missed, Is.Empty, "assets with a rigid mesh aimed at no body node (the client attaches nothing)");
        Assert.That(weapons, Is.GreaterThan(1500));
        Assert.That(rootWeapons, Is.GreaterThanOrEqualTo(99));
        Assert.That(rootTargets, Is.EquivalentTo(new[] { "113:CP", "118:MT", "156:RH" }));
    }
}
