using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every worn kfm model with a selfnode, both data sets: the self nodes its Idle_A keys, and where they hang. EquipApplier.AttachKfm
/// places each outermost node whose name starts with selfnode under the attach node (CKfmModel::vfunc_12, kfmmodel.cpp:518-544)
/// and then plays Idle_A (vfunc_6, :403-408), whose controllers stay bound to that node and keep writing its local there. The
/// clip writes the self bone's pose straight, which is that local only while the placement (the target node's offset times the
/// dummy) is the identity. Restore: 652 kfm assets with a selfnode (499 kfm files), 630 with self bones, 350 of them with an
/// Idle_A, 249 self nodes keyed (112 on weapons, whose dummy moves the stance carrier, StanceCarrier, not the self node); GMS2:
/// 704 (453), 685, 329, 223 (111). No keyed non-weapon has a dummy or a target that is a body mesh rather than a bone.
/// </summary>
[DataFixture]
public class ItemKfmSelfBoneIdleSweepTests
{
    [Test, GameData]
    public void WornIdleKeysOfSelfNodesHangOnAnUnmovedPlace()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        ModelData Body(string entry) => ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Character", entry)));
        var bodies = new[] { Body("male/m_body.nif"), Body("female/f_body.nif") };
        const string archive = "Resource/Model/Item";
        var kfms = new Dictionary<string, KfmFile>(StringComparer.Ordinal);
        var idles = new Dictionary<string, KfAnimation>(StringComparer.Ordinal);
        var checkedPairs = new HashSet<(string, string, string)>();
        int assets = 0, withSelfBones = 0, withIdle = 0, onWeapons = 0;
        var keyed = new List<string>();
        var moved = new List<string>();
        foreach (var (id, slot, a, md) in items.Assets())
        {
            string self = (string)a.Attribute("selfnode");
            string name = ((string)a.Attribute("name") ?? "").Trim();
            if (string.IsNullOrEmpty(self) || name.Length == 0 || name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) || md == null) continue;
            assets++;
            string kfmName = name.Replace("urn:gamebryo-animation:", "").Replace("urn:", "").ToLowerInvariant();
            if (!kfms.TryGetValue(kfmName, out var kfm))
            {
                string entry = packs.FindByFileName(archive, kfmName + ".kfm");
                kfm = entry == null ? null : KfmFile.LoadEntry(packs, archive, entry);
                kfms[kfmName] = kfm;
                KfAnimation idle = null;
                if (kfm?.ByName("Idle_A") is { } s)
                {
                    string kfEntry = entry[..(entry.LastIndexOf('/') + 1)] + Path.GetFileName(s.KfPath.Replace('\\', '/')).ToLowerInvariant();
                    try { idle = packs.Exists(archive, kfEntry) ? KfAnimation.Read(spec, packs.Read(archive, kfEntry), s.Name) : null; }
                    catch (Exception) { }    // an unreadable kf plays nothing
                }
                idles[kfmName] = idle;
            }
            // the self nodes as AttachKfm takes them: the outermost bones whose name starts with selfnode
            bool Self(int b) => md.Bones[b].Name != null && md.Bones[b].Name.StartsWith(self, StringComparison.Ordinal);
            bool Under(int b) { for (int u = md.Bones[b].Parent; u >= 0; u = md.Bones[u].Parent) if (Self(u)) return true; return false; }
            var selfBones = Enumerable.Range(0, md.Bones.Count).Where(b => Self(b) && !Under(b)).Select(b => md.Bones[b].Name).ToList();
            if (selfBones.Count == 0) continue;
            withSelfBones++;
            if (idles[kfmName] is not { } kf) continue;
            withIdle++;
            if (!checkedPairs.Add((slot, kfmName, self))) continue;
            foreach (var bone in selfBones.Where(kf.Channels.ContainsKey))
            {
                keyed.Add($"{id} {slot} {kfmName}: {bone}");
                if (slot is "RH" or "LH") { onWeapons++; continue; }
                if (Placement(a, bodies) is { } why) moved.Add($"{id} {slot} {kfmName}: {bone} ({why})");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {assets} kfm assets with a selfnode ({kfms.Count(kv => kv.Value != null)} kfm files), " +
            $"{withSelfBones} with self bones, {withIdle} of them with an Idle_A; Idle_A channels on a self node: {keyed.Count}, " +
            $"{onWeapons} of them on weapons; on a moved attach node: {moved.Count}" +
            (moved.Count > 0 ? ": " + string.Join(" | ", moved.Take(12)) : "") +
            (keyed.Count > 0 ? "; keyed: " + string.Join(" | ", keyed.Take(12)) : ""));
        Assert.That(withIdle, Is.GreaterThan(0), "worn kfm models with self bones play an Idle_A");
        Assert.That(keyed, Is.Not.Empty, "worn Idle_A clips key self nodes (11300558's Bip01 Head, 11050025's Point01)");
        Assert.That(moved, Is.Empty, "a keyed self node whose attach node a dummy or a body mesh moves: its clip needs placing");
    }

    /// <summary>Why a non-weapon asset's self nodes hang on a moved place (EquipApplier.AttachKfm: target local times the
    /// dummy), or null: a dummy that applies without a sequence and is not zero, or a target that is no body bone but a body
    /// mesh with a local (ModelData.FindBodyAttach).</summary>
    static string Placement(XElement a, ModelData[] bodies)
    {
        if (a.Elements("dummy").Any(d => string.IsNullOrEmpty((string)d.Attribute("sequence")) &&
                (NotZero((string)d.Attribute("translation")) || NotZero((string)d.Attribute("rotation")))))
            return "dummy";
        string target = (string)a.Attribute("targetnode") ?? "Bip01 Head";
        bool replace = (string)a.Attribute("replace") == "1";
        foreach (var body in bodies)
        {
            if (body.Bones.Any(b => (b.FileName ?? b.Name) == target)) continue;
            if (body.FindBodyAttach(target, replace).Local is { } l && !Identity(l)) return "body mesh " + target;
        }
        return null;
    }

    static bool NotZero(string v) => (v ?? "").Split(',').Any(p =>
        double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && Math.Abs(d) > 1e-6);

    static bool Identity(Xform x)
    {
        if (Math.Abs(x.T.X) + Math.Abs(x.T.Y) + Math.Abs(x.T.Z) > 1e-6 || Math.Abs(x.S - 1) > 1e-6) return false;
        for (int i = 0; i < 9; i++) if (Math.Abs(x.R[i] - (i % 4 == 0 ? 1 : 0)) > 1e-6) return false;
        return true;
    }
}
