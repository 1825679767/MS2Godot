using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every item model's groups, both data sets. CEquipment::FUN_1411ec190 stores a worn item in the slot of each group of its
/// model (CItem::GetEquipSlot, item.cpp:1972), and the client's Lower tag (FUN_1411e46b0, equipment.cpp:1290-1320) hides an
/// item under a usable one in any of those slots; EquipApplier.Drawn (WornEquips.Drawn) reads the groups by slot name
/// (EquipApplier.GroupSlots). The cap, hair, ear and face picks (FUN_1411e1860 for slots 6, 1, 0x12, 0xe) are the drawn items
/// only while no model groups one of those slots with another slot.
/// This test fails when a group names a slot that is not an equip slot name (an empty name is counted: GMS2's 200xxxxx models), or a model groups CP, HR, ER or FA with
/// another slot; it lists every multi-slot group set (restore: RH+LH 988, CL+PA 504; GMS2: 964, 488).
/// </summary>
[DataFixture]
public class ItemSlotPickSweepTests
{
    static readonly HashSet<string> SlotNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SK", "HR", "FA", "FD", "LH", "RH", "CP", "MT", "CL", "PA", "GL", "SH", "FH", "EY", "EA", "PD", "RI", "BE", "ER", "OH",
    };
    static readonly string[] PickedAlone = { "CP", "HR", "ER", "FA" };

    [Test, GameData]
    public void NoItemModelGroupsTheCapHairEarOrFaceWithAnotherSlot()
    {
        using var packs = new PackSet(DataSets.Dir());
        var sets = new Dictionary<string, List<string>>();
        var bad = new List<string>();
        var unread = new UnreadFiles();
        int n = 0, unnamed = 0;
        for (int prefix = 100; prefix < 1000; prefix++)
        {
            string xmlEntry = $"itemmodel/{prefix}.xml";
            var x = unread.Read(xmlEntry, () => packs.Exists("Xml", xmlEntry) ? PackXml.Parse(packs.Read("Xml", xmlEntry)) : PerFileTable.ItemModels(packs, prefix));
            foreach (var im in x?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            {
                n++;
                var names = (im.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
                    .Select(s => ((string)s.Attribute("name") ?? "").Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                string id = (string)im.Attribute("id");
                if (names.Remove("")) unnamed++;   // GMS2 200xxxxx models: no slot, GroupSlots counts none
                foreach (var name in names)
                    if (!SlotNames.Contains(name)) bad.Add($"{id}: group slot \"{name}\" is not an equip slot name");
                if (names.Count < 2) continue;
                string key = string.Join("+", names);
                if (!sets.TryGetValue(key, out var l)) sets[key] = l = new();
                l.Add(id);
                if (names.Any(nm => PickedAlone.Contains(nm, StringComparer.OrdinalIgnoreCase)))
                    bad.Add($"{id}: groups {key}, a cap / hair / ear / face pick could differ from the drawn item");
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {n} item models, {unnamed} with an unnamed group");
        foreach (var (k, l) in sets.OrderByDescending(p => p.Value.Count))
            TestContext.Progress.WriteLine($"  {k}: {l.Count} [{string.Join(",", l.Take(6))}]");
        unread.Check();
        Assert.That(n, Is.GreaterThan(0));
        Assert.That(sets, Is.Not.Empty, "the data has multi-slot models (CL+PA overalls, RH+LH weapons)");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
