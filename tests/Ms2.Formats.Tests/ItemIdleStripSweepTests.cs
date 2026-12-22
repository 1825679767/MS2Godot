using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every swoosh and chaoslight part of every item's four idle effects (idle, battleIdle: slot 0 on the item's attach node;
/// characterIdle, characterBattleIdle: slot 1 on the owner's graph, FUN_141202bd0, equipmodel.cpp:1113-1131), both data sets.
/// EquipApplier.StripOrLight makes them; a swoosh's two trail nodes are looked up by name under the bound node
/// (CSwooshEffect::vfunc_4, swoosheffectparam.cpp:484-517), so each must be a node of the item's model or of a nif part of
/// the same effect (hung under that node), or no trail is drawn. No item names a body bone as a trail node.
/// </summary>
[DataFixture]
public class ItemIdleStripSweepTests
{
    static readonly string[] Attributes = { "idle", "battleIdle", "characterIdle", "characterBattleIdle" };

    [Test, GameData]
    public void EveryItemIdleSwooshFindsItsTrailNodes()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        items.CharacterIdle();    // fills the itemPreset redirects
        var table = new EffectTable(packs);
        var effectNodes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        HashSet<string> NodesOf(string filePath)
        {
            string entry = filePath.Replace('\\', '/').ToLowerInvariant();
            if (effectNodes.TryGetValue(entry, out var set)) return set;
            set = new HashSet<string>(StringComparer.Ordinal);
            if (packs.Exists("Resource/Model/Effect", entry))
            {
                var md = ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", entry)));
                foreach (var b in md.Bones) if ((b.FileName ?? b.Name) is { } n) set.Add(n);
                foreach (var m in md.Meshes) if ((m.FileName ?? m.Name) is { } n) set.Add(n);
            }
            return effectNodes[entry] = set;
        }

        int swooshes = 0, chaos = 0, slot0 = 0, onModel = 0, onPart = 0;
        var wearers = new SortedSet<int>();
        var missing = new List<string>();
        foreach (var (id, names) in IdleNames(packs))
            for (int k = 0; k < 4; k++)
            {
                if (names[k].Length == 0 || table.Get(names[k]) is not { } parts) continue;
                foreach (var p in parts)
                {
                    if (p.TypeId == EffectSkipTable.TypeChaosLight) { chaos++; wearers.Add(id); continue; }
                    if (p.TypeId != EffectSkipTable.TypeSwoosh || p.Strip == null) continue;
                    swooshes++; wearers.Add(id);
                    if (k < 2) slot0++;
                    var model = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var (md, _, _) in items.Models(id))
                    {
                        foreach (var b in md.Bones) if ((b.FileName ?? b.Name) is { } n) model.Add(n);
                        foreach (var m in md.Meshes) if ((m.FileName ?? m.Name) is { } n) model.Add(n);
                    }
                    var hung = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var q in parts.Where(q => q.TypeId == EffectSkipTable.TypeNif && !string.IsNullOrEmpty(q.FilePath)))
                        hung.UnionWith(NodesOf(q.FilePath));
                    foreach (var n in new[] { p.Strip.Node1, p.Strip.Node2 })
                    {
                        if (model.Contains(n ?? "")) onModel++;
                        else if (hung.Contains(n ?? "")) onPart++;
                        else missing.Add($"item {id} {Attributes[k]} {names[k]}: trail node [{n}] is in neither the item's model nor the effect's nif parts");
                    }
                }
            }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {swooshes} swoosh parts ({slot0} in slot 0), {chaos} chaoslight parts, " +
            $"{wearers.Count} items; trail nodes on the item model {onModel}, on a hung nif part {onPart}");
        items.Unread.Check();
        Assert.That(swooshes, Is.GreaterThan(0), "the data has item idle swooshes (the seahorse hat, the khanjar daggers)");
        Assert.That(chaos, Is.GreaterThan(0), "the data has item idle chaoslights (the guide weapons)");
        Assert.That(missing, Is.Empty, string.Join("\n", missing.Take(20)));
    }

    /// <summary>Each item's four idle effect names (empty when unset), from itemdata/ and the per-item item/ files.</summary>
    internal static IEnumerable<(int Id, string[] Names)> IdleNames(PackSet packs)
    {
        var names = new SortedDictionary<int, string[]>();
        foreach (var entry in packs.List("Xml").Where(e => (e.StartsWith("itemdata/", StringComparison.Ordinal) || e.StartsWith("item/", StringComparison.Ordinal)) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch (System.Xml.XmlException) { continue; }
            bool perFile = entry.StartsWith("item/", StringComparison.Ordinal);
            var rows = perFile ? new[] { x.Root } : x.Root?.Elements("item") ?? Enumerable.Empty<XElement>();
            foreach (var e in rows)
            {
                if (e == null) continue;
                string idText = perFile ? Path.GetFileNameWithoutExtension(entry) : (string)e.Attribute("id");
                if (!int.TryParse(idText, out int id)) continue;
                var fx = e.Descendants("effect").FirstOrDefault();
                if (fx == null) continue;
                names[id] = Attributes.Select(a => ((string)fx.Attribute(a) ?? "").Trim()).ToArray();
            }
        }
        return names.Select(kv => (kv.Key, kv.Value));
    }
}
