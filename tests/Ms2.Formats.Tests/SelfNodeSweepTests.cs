using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every nif asset of every item, both data sets: the meshes its self node collects (ModelData.SelfCollected, the client's
/// FUN_141422110 walk, itemugcmesh.cpp:293-318, attached by CNifModel::vfunc_12/13, nifmodel.cpp:232-290). Assets of one
/// item that name the same file (a dress's CL and PA) draw no mesh twice on one node of one wearer (an asset's gender: 0 male, 1 female,
/// 2 both), and the item files with meshes that the
/// self node walk collects nothing of are the named ones below (EquipApplier draws such an asset whole, a STILL-OPEN there).
/// </summary>
[DataFixture]
public class SelfNodeSweepTests
{
    /// <summary>Item files with meshes that no asset draws a mesh of, per data set, with the reason.</summary>
    static readonly Dictionary<string, string> DrawNothing = new(StringComparer.Ordinal)
    {
        // the halloween hat: self node CP, no node named CP*; its one mesh, the Editable Mesh skin, sits on the root
        ["11301375 11304810_c_cphalloween04_a.nif"] = "no CP node, the skin sits on the root",
        ["11304810 11304810_c_cphalloween04_a.nif"] = "no CP node, the skin sits on the root",
        ["11320365 11304810_c_cphalloween04_a.nif"] = "no CP node, the skin sits on the root",
        // self node MT_Point01 holds empty nodes only; the MTA:0 and MT skins hang on the nif's root
        ["11800371 11800371_c_mthalloween07.nif"] = "MT_Point01 is empty, the meshes sit on the root",
    };
    static readonly Dictionary<string, string> DrawNothingGms2 = new(StringComparer.Ordinal)
    {
        // the halloween hat: self node CP, no node named CP*; its one mesh, the Editable Mesh skin, sits on the root
        ["11301375 11304810_c_cphalloween04_a.nif"] = "no CP node, the skin sits on the root",
        ["11304810 11304810_c_cphalloween04_a.nif"] = "no CP node, the skin sits on the root",
        ["11320365 11304810_c_cphalloween04_a.nif"] = "no CP node, the skin sits on the root",
        // GMS2 tails and fairies: self node Point01 (empty, or not in the file: MT_Point01), the MT skin on the root
        ["11850035 11850035_c_whitetigertail.nif"] = "Point01 is empty, the skin sits on the root",
        ["11850036 11850036_c_tigertail.nif"] = "Point01 is empty, the skin sits on the root",
        ["11850044 11850044_m_ifritfairy.nif"] = "no node Point01 (MT_Point01), the skin sits on the root",
        ["11850044 11850044_f_ifritfairy.nif"] = "no node Point01 (MT_Point01), the skin sits on the root",
        ["11850045 11850045_m_platinumfairy.nif"] = "no node Point01 (MT_Point01), the skin sits on the root",
        ["11850045 11850045_f_platinumfairy.nif"] = "no node Point01 (MT_Point01), the skin sits on the root",
    };

    [Test, GameData]
    public void EveryItemNifDrawsWhatItsSelfNodeCollects()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        var files = new HashSet<string>(StringComparer.Ordinal);
        // per item file and node (target node / attach node: a knuckle or dagger pair hangs one file on both hands): how many assets a male (0) and a female (1) wearer draws each mesh with (asset gender 0, 1, or 2 both)
        var byFile = new Dictionary<string, (ModelData Md, int[,] Times)>(StringComparer.Ordinal);
        int assets = 0, meshless = 0, dropping = 0, dropped = 0, kept = 0, whole = 0;
        foreach (var (id, _, a, md) in items.Assets())
        {
            string name = ((string)a.Attribute("name") ?? "").Trim();
            if (md == null || !name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
            assets++;
            if (md.Meshes.Count == 0) { meshless++; continue; }   // empty.nif and the like
            string file = $"{id} {Path.GetFileName(name).ToLowerInvariant()}";
            files.Add(file);
            string key = $"{file} on [{((string)a.Attribute("targetnode") ?? "").Trim()}/{((string)a.Attribute("attachnode") ?? "").Trim()}]";
            if (!byFile.TryGetValue(key, out var e)) byFile[key] = e = (md, new int[2, md.Meshes.Count]);
            string g = ((string)a.Attribute("gender") ?? "2").Trim();
            var c = md.SelfCollected((string)a.Attribute("selfnode"));
            if (c == null) whole++;
            int d = 0;
            for (int k = 0; k < md.Meshes.Count; k++)
                if (c == null || c[k])
                {
                    kept++;
                    for (int w = 0; w < 2; w++) if (g == "2" || g == "" || g == w.ToString()) e.Times[w, k]++;
                }
                else d++;
            if (d > 0) { dropping++; dropped += d; }
        }
        var twice = new List<string>();
        var drawing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, e) in byFile)
        {
            bool any = false;
            for (int k = 0; k < e.Md.Meshes.Count; k++)
                for (int w = 0; w < 2; w++)
                {
                    any |= e.Times[w, k] > 0;
                    if (e.Times[w, k] > 1) twice.Add($"{key}: mesh [{e.Md.Meshes[k].FileName}] drawn by {e.Times[w, k]} assets on a {(w == 0 ? "male" : "female")}");
                }
            if (any) drawing.Add(key[..key.IndexOf(" on [", StringComparison.Ordinal)]);
        }
        var nothing = new SortedSet<string>(files.Where(f => !drawing.Contains(f)), StringComparer.Ordinal);
        bool gms2 = DataSets.Var == "MS2_GMS2_DATA";
        var want = new SortedSet<string>((gms2 ? DrawNothingGms2 : DrawNothing).Keys, StringComparer.Ordinal);
        TestContext.Progress.WriteLine($"{DataSets.Var}: {assets} nif assets ({meshless} with no mesh, {whole} draw the whole file), {dropping} leave {dropped} meshes out, " +
            $"{kept} meshes drawn; {files.Count} item files, {nothing.Count} draw nothing: {string.Join(", ", nothing)}");
        items.Unread.Check();
        Assert.That(assets, Is.GreaterThan(5000));
        Assert.That(dropping, Is.GreaterThan(1000), "dresses and suits name one nif from several slots, each slot draws its own meshes");
        Assert.That(twice, Is.Empty, string.Join("\n", twice.Take(20)));
        Assert.That(nothing, Is.EquivalentTo(want), $"item files drawing nothing: {string.Join(", ", nothing)}");
    }

    /// <summary>
    /// The nodes of a rigid (nif) item that its idle effects hang on or trail from (a part's parentNode, a swoosh's two trail
    /// nodes) and that are no mesh, in the asset's self nodes (a biped node of a glove's file is not made): the applier makes each an empty node at its rest place (EquipApplier.SelfNodes / SlotNode),
    /// so it does not follow the nif's transform controllers. The client's node is the nif's own and moves with them
    /// (NiNode::UpdateDownwardPass, NiNode.cpp:194-203). No such node, nor a node above it in the nif, has a controller, both
    /// data sets: the rest place is where the client's node stays.
    /// </summary>
    [Test, GameData]
    public void NoItemEffectNodeOfARigidItemIsMovedByAController()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        items.CharacterIdle();    // fills the itemPreset redirects
        var table = new EffectTable(packs);
        var animated = new Dictionary<ModelData, HashSet<string>>();
        HashSet<string> Animated(ModelData md, string asset)
        {
            if (animated.TryGetValue(md, out var set)) return set;
            set = new HashSet<string>(StringComparer.Ordinal);
            string entry = asset.Trim().Replace('\\', '/')["Data/Resource/Model/Item/".Length..].ToLowerInvariant();
            if (KfAnimation.FromControllers(NifFile.Load(spec, packs.Read("Resource/Model/Item", entry))) is { } kf) set.UnionWith(kf.Channels.Keys);
            return animated[md] = set;
        }
        int named = 0, onNode = 0, outside = 0, withControllers = 0;
        var moved = new List<string>();
        foreach (var (id, names) in ItemIdleStripSweepTests.IdleNames(packs))
            foreach (string fx in names)
            {
                if (fx.Length == 0 || table.Get(fx) is not { } parts) continue;
                var nodes = parts.Select(p => p.ParentNode)
                    .Concat(parts.Where(p => p.TypeId == EffectSkipTable.TypeSwoosh && p.Strip != null).SelectMany(p => new[] { p.Strip.Node1, p.Strip.Node2 }))
                    .Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal);
                foreach (string n in nodes)
                {
                    named++;
                    foreach (var (a, md) in items.AssetsOf(id))
                    {
                        string asset = (string)a.Attribute("name") ?? "";
                        if (md == null || !asset.Trim().EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
                        if (md.Meshes.Any(m => (m.FileName ?? m.Name) == n)) continue;
                        int b = md.Bones.FindIndex(x => (x.FileName ?? x.Name) == n);
                        if (b < 0) continue;
                        // only a node in the asset's self subtree is made (SlotNode); a biped node of a glove's file is not
                        string self = (string)a.Attribute("selfnode") ?? "";
                        bool inSelf = self.Length > 0 && md.RootName == self;
                        for (int u = b; u >= 0 && !inSelf; u = md.Bones[u].Parent)
                            inSelf = self.Length > 0 && (md.Bones[u].Name ?? "").StartsWith(self, StringComparison.Ordinal);
                        if (!inSelf) { outside++; continue; }
                        onNode++;
                        var anim = Animated(md, asset);
                        if (anim.Count > 0) withControllers++;
                        for (int u = b; u >= 0; u = md.Bones[u].Parent)
                            if (anim.Contains(md.Bones[u].FileName ?? md.Bones[u].Name ?? ""))
                            { moved.Add($"item {id} {fx}: node [{n}] of {asset.Trim()} is moved by the controller on [{md.Bones[u].FileName ?? md.Bones[u].Name}]"); break; }
                    }
                }
            }
        TestContext.Out.WriteLine($"{DataSets.Var}: {named} effect node names; {onNode} are an empty node in a nif asset's self nodes ({withControllers} in a nif with controllers), {outside} a node outside them; moved {moved.Count}");
        items.Unread.Check();
        Assert.That(onNode, Is.GreaterThan(0), "item effects hang on nif nodes (the caps' CP nodes)");
        Assert.That(moved, Is.Empty, string.Join("\n", moved.Take(20)));
    }

    /// <summary>
    /// The weapons (an asset in an RH or LH group) that keep their own skeleton with the nif's root as their self node
    /// (EquipApplier.OwnSkeleton's Own.Root: ani unset, a skin weighted to a bone the body lacks, selfnode = the root's
    /// name), both data sets. The client moves a weapon between its sheathed and hand nodes by re-parenting its attach node
    /// (FUN_141201d50, equipmodel.cpp:931-965), whatever the model under it, so each of these takes the stance as a rigid
    /// weapon does (EquipApplier.AttachOwn binds its model root into the weapon rig). The kfm weapons take it the same way
    /// (EquipApplier.AttachKfm): per set 28 hang on a back or side node and move to the hand; the ones whose hook node is
    /// already the hand node, or the scene root (restore 99, GMS2 98), stay put as the client's same-name check does.
    /// </summary>
    [Test, GameData]
    public void EveryWeaponThatKeepsItsOwnSkeletonIsListed()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        var body = ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Character", "male/m_body.nif")))
            .Bones.Select(b => b.FileName ?? b.Name).ToHashSet(StringComparer.Ordinal);
        var bySlot = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var weapons = new SortedSet<string>(StringComparer.Ordinal);
        var kfmTargets = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var kfmFirst = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, slot, a, md) in items.Assets())
        {
            string asset = ((string)a.Attribute("name") ?? "").Trim();
            if (slot is "RH" or "LH" && !asset.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) && asset.Length > 0)
            {
                string k = $"{slot} {(string)a.Attribute("targetnode")} -> {(string)a.Attribute("attachnode")}";
                kfmTargets[k] = kfmTargets.GetValueOrDefault(k) + 1;
                kfmFirst.TryAdd(k, id);
            }
            if (md == null || !asset.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) || (string)a.Attribute("ani") == "1") continue;
            string self = (string)a.Attribute("selfnode") ?? "";
            if (self.Length == 0 || md.RootName != self) continue;
            bool own = false;
            foreach (var m in md.Meshes.Where(m => m.Skinned))
            {
                var used = m.SkinJoints?.Used ?? Enumerable.Range(0, md.Bones.Count).ToArray();
                own = used.Any(i => !body.Contains(md.Bones[i].FileName ?? md.Bones[i].Name ?? ""));
                if (own) break;
            }
            if (!own) continue;
            bySlot[slot ?? ""] = bySlot.GetValueOrDefault(slot ?? "") + 1;
            if (slot is "RH" or "LH") weapons.Add($"{id} {slot} {asset[(asset.LastIndexOfAny(new[] { '/', '\\' }) + 1)..]}");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: own-skeleton root assets by slot: {string.Join(", ", bySlot.Select(kv => $"{kv.Key} {kv.Value}"))}");
        TestContext.Out.WriteLine($"{DataSets.Var}: kfm weapon assets by target -> attach node: {string.Join(", ", kfmTargets.Select(kv => $"{kv.Key} {kv.Value} (first {kfmFirst[kv.Key]})"))}");
        foreach (var w in weapons) TestContext.Out.WriteLine($"{DataSets.Var}: weapon {w}");
        items.Unread.Check();
        Assert.That(bySlot.Values.Sum(), Is.GreaterThan(0), "caps keep their own skeleton (the bunny ears)");
        Assert.That(weapons, Is.EquivalentTo(DataSets.Var == "MS2_GMS2_DATA" ? OwnWeaponsGms2 : OwnWeapons));
    }

    static readonly string[] OwnWeapons = { "14000107 LH 14000107_Halloween_Spellbook.nif" };
    static readonly string[] OwnWeaponsGms2 = { "14000107 LH 14000107_Halloween_Spellbook.nif" };
}
