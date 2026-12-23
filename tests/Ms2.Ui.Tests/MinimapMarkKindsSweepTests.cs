using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every kind of mark the client's minimap makes (the Build and Update functions of uiminimapentity.cpp), over every field of the
/// data: the field keeps the entities each kind is made from, each one has its mark, and the movie has the picture for its icon
/// ("minimap_entity_" + icon). An icon without a picture draws nothing in the client either, so those are only the data's own.
/// </summary>
[NonParallelizable]
[DataFixture]
public class MinimapMarkKindsSweepTests
{
    sealed class Kind
    {
        public int Objects, Marked, Dropped;
        public readonly HashSet<string> Fields = new();
        public readonly SortedDictionary<string, int> Icons = new(StringComparer.Ordinal);

        public void Add(string field, string icon, bool kept)
        {
            Objects++;
            Fields.Add(field);
            if (!kept) Dropped++;
            if (string.IsNullOrEmpty(icon)) return;
            Marked++;
            Icons[icon] = Icons.GetValueOrDefault(icon) + 1;
        }
    }

    static bool IsModel(FieldEntity e, string model) => string.Equals(e.ModelName, model, StringComparison.OrdinalIgnoreCase) || e.HasMixin(model);

    [Test, GameData]
    public void EveryKindOfMarkIsKeptMarkedAndHasItsPicture()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var meta = FieldMeta.Load(packs);
        var npcs = new NpcTable(packs, "en");
        var rooms = GameTables.Shared(packs, "en").DungeonRooms;
        var icons = new MinimapIcons(packs, npcs, new GameStrings(packs, "en"), meta.FieldNpcs, meta.TaxiStations.Keys) { DungeonRooms = () => rooms };
        var table = InteractObjectTable.Shared(packs);
        var kinds = new SortedDictionary<string, Kind>(StringComparer.Ordinal);
        Kind Of(string name) => kinds.TryGetValue(name, out var k) ? k : kinds[name] = new Kind();
        int fields = 0, dungeonPortals = 0;
        var roomNames = new GameStrings(packs, "en").SharedIds("stringfieldenterance");
        List<string> unnamed = new(), ownNames = new();

        foreach (var entry in packs.List(XBlock.Archive).Where(e => e.StartsWith("xblock/") && e.EndsWith(".xblock")))
        {
            XBlock xb;
            try { xb = XBlock.Parse(packs.Read(XBlock.Archive, entry)); } catch (Exception) { continue; }
            var ents = xb.Entities.Select(en => new FieldEntity { Raw = en, Flat = flats.Get(en.ModelName) }).ToList();
            string field = entry["xblock/".Length..^".xblock".Length];
            int.TryParse(field.Split('_')[0], out int fieldId);
            fields++;
            var telescopes = MinimapIcons.TelescopeMarks(ents, () => table);
            int marked = 0;
            foreach (var e in ents)
            {
                bool kept = FieldKeptEntities.Kept(e);
                if (IsModel(e, MinimapIcons.TelescopeModel))
                {
                    bool has = MinimapIcons.TelescopeMarked(table.Get((int)e.Number("interactID")));
                    if (has) marked++;
                    Of("telescope").Add(field, has ? MinimapIcons.Telescope(false).Icon : null, kept);
                }
                if (IsModel(e, "MS2TaxiStation")) Of("taxi").Add(field, MinimapIcons.Taxi(true, false).Icon, kept);
                if (IsModel(e, "MS2Minimap")) Of("map object").Add(field, MinimapIcons.MapObject(e.Get("MinimapIconFrame")).Icon, kept);
                if (e.HasMixin("MS2TriggerMesh") || e.HasMixin("MS2TriggerActor"))
                    Of("trigger object").Add(field, string.IsNullOrEmpty(e.Get("MinimapIconFrame")) ? null : "triggerobject", kept);
                if (e.HasMixin("MS2InteractObject"))
                {
                    var (icon, type) = MinimapIcons.InteractRowOf(packs, (int)e.Number("interactID"));
                    Of("interact object type " + type.ToString("D2")).Add(field, icon, kept);
                }
                // CPortal::GetName: the ones without a destination's map name
                if (e.HasMixin("Portal") && ((int)e.Number("PortalType") == 0x11 || (int)e.Number("TargetFieldSN") == 0))
                {
                    int type = (int)e.Number("PortalType"), id = (int)e.Number("PortalID");
                    string name = icons.PortalName(fieldId, (int)e.Number("TargetFieldSN"), type, id);
                    if (type == 0x11)
                    {
                        dungeonPortals++;
                        string want = roomNames.GetValueOrDefault(id);
                        Assert.That(name, Is.EqualTo(want), $"{field} portal {id}");
                        if (string.IsNullOrEmpty(want)) unnamed.Add($"{field}:{id}");
                    }
                    else if (!string.IsNullOrEmpty(name)) ownNames.Add($"{field}:{id}");
                }
                if (e.HasMixin("Portal"))
                    Of("portal type " + ((int)e.Number("PortalType")).ToString("D2")).Add(field, icons.PortalIcon((int)e.Number("PortalType"), (int)e.Number("PortalID")), true);
            }
            Assert.That(telescopes, Has.Count.EqualTo(marked), field + " telescopes");
        }
        foreach (var (field, own) in meta.FieldNpcs)
            foreach (int id in own)
                if (npcs.Find(id) is { } row)
                    Of("npc").Add(field.ToString(), MinimapIcons.NpcIcon(row) is var icon && icon == "empty" ? null : icon, true);
        if (rooms != null)
            foreach (var r in rooms.RoomList)
                Of("dungeon room").Add(r.Id.ToString(), icons.PortalIcon(8, (int)r.Id), true);
        // the ones made from messages: players, pets, portals of the field, buddies' homes, storm and ping
        foreach (var icon in new[] { "player", "other", MinimapIcons.TamingPet.Icon, MinimapIcons.MyHome.Icon,
                     "friend_home", "event_portal", "boss_portal", "boss_portal_special", "dungeon", "dungeon_special", "portal", "quest", "quest_target_monster",
                     "quest_target_object", "watchtower", "storm", "storm_preview", "ping", "elite_boss", "boss", "event_boss", "gatekeeper", "friendly", "enemy" })
            Of("from messages").Add("-", icon, true);

        var movies = TestData.Movies(packs);
        var (_, player) = movies.Open(new MinimapController().Movie, r => r.Budget = 200_000_000);
        player.RT.Budget = 0;   // the look-ups below are outside a guard
        var symbols = kinds.Values.SelectMany(k => k.Icons.Keys).Distinct().ToDictionary(i => i, i => !Rt.IsUndef(player.RT.GetGlobal("minimap_entity_" + i)));

        TestContext.Out.WriteLine($"{DataSets.Var}: {fields} fields");
        foreach (var (name, k) in kinds)
        {
            var without = k.Icons.Where(i => !symbols[i.Key]).Select(i => $"{i.Key}={i.Value}").ToList();
            TestContext.Out.WriteLine($"{name}: {k.Objects} objects in {k.Fields.Count} fields, {k.Marked} with an icon ({k.Icons.Count} icons), "
                + $"{k.Dropped} not kept{(without.Count > 0 ? ", no picture: " + string.Join(" ", without) : "")}");
        }
        TestContext.Out.WriteLine($"portals of type 0x11: {dungeonPortals}, without a name in the data: {string.Join(" ", unnamed)}; portals with a name of their own: {string.Join(" ", ownNames)}");
        Assert.That(dungeonPortals, Is.GreaterThan(unnamed.Count), "dungeon entrances with their room's name");
        Assert.Multiple(() =>
        {
            foreach (var (name, k) in kinds) Assert.That(k.Dropped, Is.Zero, name + ": entities the field drops before the marks are made");
            foreach (var name in new[] { "telescope", "taxi", "map object", "trigger object", "npc", "portal type 00", "interact object type 09" })
                Assert.That(kinds.GetValueOrDefault(name)?.Marked ?? 0, Is.GreaterThan(0), name);
        });
    }
}
