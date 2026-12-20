using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The minimap's tables read from the player's data: the streamed interact object rows and the shared field meta table
/// give what the XDocument reads of the same files gave.
/// </summary>
[DataFixture]
public class MinimapIconsTablesTests
{
    static PackSet Packs()
    {
        var d = DataSets.Dir();
        return new PackSet(d);
    }

    [Test]
    [GameData]
    public void InteractRowsMatchTheTree()
    {
        using var packs = Packs();
        if (!packs.Exists("Xml", "table/interactobject.xml")) Assert.Ignore("no interact object table");
        // CInteractObjectData::LoadAll: both files, the last available row of an id wins
        var tree = new Dictionary<int, (string, int)>();
        foreach (var entry in new[] { "table/interactobject.xml", "table/interactobject_mastery.xml" })
            if (packs.Exists("Xml", entry))
                foreach (var row in GameStrings.Parse(packs.Read("Xml", entry)).Root!.Elements("interact").Where(r => FeatureElements.IsAvailable(packs, r)))
                    if (int.TryParse((string)row.Attribute("id"), out int id))
                    {
                        int.TryParse((string)row.Attribute("type"), out int type);
                        tree[id] = ((string)row.Element("display")?.Attribute("minimapIcon") ?? "", type);
                    }
        var streamed = MinimapIcons.InteractRows(packs);
        Assert.That(streamed, Has.Count.EqualTo(tree.Count));
        Assert.That(tree.Values.Count(v => v.Item1 != ""), Is.GreaterThan(0), "no row has a minimap icon");
        foreach (var (id, v) in tree)
            Assert.That(streamed[id], Is.EqualTo(v), $"interact {id}");
    }

    [Test]
    [GameData]
    public void SharedFieldMetaGivesTheSamePortalNpcsAndTaxis()
    {
        using var packs = Packs();
        var entry = FieldMeta.EntryOf(packs);
        Assert.That(entry, Is.Not.Null, "no field meta table");
        // the tree read MinimapIcons did before: <npc id><field id/></npc> (npcs in the npc table only) and <taxiStation field/>
        var root = GameStrings.Parse(packs.Read(FieldMeta.Archive, entry)).Root!;
        var npcs = new NpcTable(packs, "en");
        var fieldNpcs = new Dictionary<int, List<int>>();
        var taxis = new HashSet<int>();
        foreach (var t in root.Elements("taxiStation"))
            if (int.TryParse((string)t.Attribute("field"), out int tf)) taxis.Add(tf);
        foreach (var n in root.Elements("npc"))
        {
            if (!int.TryParse((string)n.Attribute("id"), out int id) || npcs.Find(id) == null) continue;
            foreach (var f in n.Elements("field"))
                if (int.TryParse((string)f.Attribute("id"), out int fid))
                {
                    if (!fieldNpcs.TryGetValue(fid, out var list)) fieldNpcs[fid] = list = new List<int>();
                    list.Add(id);
                }
        }
        var meta = FieldMeta.Load(packs);
        Assert.That(meta.TaxiStations.Keys, Is.EquivalentTo(taxis));
        var text = new GameStrings(packs, "en");
        var before = new MinimapIcons(packs, npcs, text, fieldNpcs, taxis);
        var after = new MinimapIcons(packs, npcs, text, meta.FieldNpcs, meta.TaxiStations.Keys);
        int withNpc = 0;
        foreach (int field in fieldNpcs.Keys.Concat(meta.FieldNpcs.Keys).Distinct())
        {
            var a = before.PortalNpc(0, field);
            Assert.That(after.PortalNpc(0, field)?.Id, Is.EqualTo(a?.Id), $"field {field}");
            if (a != null) withNpc++;
            Assert.That(after.HasTaxi(field), Is.EqualTo(before.HasTaxi(field)), $"field {field} taxi");
        }
        Assert.That(withNpc, Is.GreaterThan(0), "no field has a portal npc");
    }

    /// <summary>IsNpcInField runs FUN_1406fbb50 on the destination: the portal npc whose (npc, field) pair has a time window is
    /// skipped while the window is shut, and found again once it is open.</summary>
    [Test]
    [GameData]
    public void PortalNpcSkipsAnNpcOutsideItsTimeWindow()
    {
        using var packs = Packs();
        var meta = FieldMeta.Load(packs);
        var npcs = new NpcTable(packs, "en");
        var text = new GameStrings(packs, "en");
        var plain = new MinimapIcons(packs, npcs, text, meta.FieldNpcs, meta.TaxiStations.Keys);
        int field = meta.FieldNpcs.Keys.First(f => plain.PortalNpc(0, f) != null);
        int npc = plain.PortalNpc(0, field).Id;
        bool open = false;
        var timed = new HashSet<(int Npc, int Field)> { (npc, field) };
        var icons = new MinimapIcons(packs, npcs, text, meta.FieldNpcs, meta.TaxiStations.Keys, null, timed, (n, f) => open);
        Assert.That(icons.PortalNpc(0, field)?.Id, Is.Not.EqualTo(npc), "shut window");
        open = true;
        Assert.That(icons.PortalNpc(0, field)?.Id, Is.EqualTo(npc), "open window");
    }

    [Test]
    [GameData]
    public void GroupNpcsFromAnOutdoorFieldSkipsAnNpcOutsideItsWindowInAClosureField()
    {
        using var packs = Packs();
        var npcs = new NpcTable(packs, "en");
        var text = new GameStrings(packs, "en");
        var fieldNpcs = new Dictionary<int, List<int>> { [100] = new() { 1 }, [200] = new() { 2 } };
        var timed = new HashSet<(int Npc, int Field)> { (2, 200) };
        bool open = false;
        var icons = new MinimapIcons(packs, npcs, text, fieldNpcs, Array.Empty<int>(), g => new[] { 100, 200 }, timed, (n, f) => open);
        Assert.That(icons.IsIndoor(0), Is.False);
        Assert.That(icons.GroupNpcs(0, 100), Is.EqualTo(new[] { 1 }), "shut window in the closure field");
        open = true;
        Assert.That(icons.GroupNpcs(0, 100), Is.EqualTo(new[] { 1, 2 }), "open window");
    }

    [Test]
    [GameData]
    public void PortalNpcNeedsItsOwnWindowOpenInTheDestinationWhenAClosureFieldListsIt()
    {
        using var packs = Packs();
        var meta = FieldMeta.Load(packs);
        var npcs = new NpcTable(packs, "en");
        var text = new GameStrings(packs, "en");
        var plain = new MinimapIcons(packs, npcs, text, meta.FieldNpcs, meta.TaxiStations.Keys);
        int field = meta.FieldNpcs.Keys.First(f => plain.PortalNpc(0, f) != null);
        int npc = plain.PortalNpc(0, field).Id;
        int other = 99999999;
        var fieldNpcs = new Dictionary<int, List<int>> { [field] = new() { npc }, [other] = new() { npc } };
        var timed = new HashSet<(int Npc, int Field)> { (npc, field) };
        bool open = false;
        var icons = new MinimapIcons(packs, npcs, text, fieldNpcs, Array.Empty<int>(), g => new[] { g, other }, timed, (n, f) => open);
        Assert.That(icons.GroupNpcs(0, field), Is.EqualTo(new[] { npc }), "listed through the other closure field");
        Assert.That(icons.PortalNpc(0, field), Is.Null, "its pair in the destination is shut");
        open = true;
        Assert.That(icons.PortalNpc(0, field)?.Id, Is.EqualTo(npc));
    }
}
