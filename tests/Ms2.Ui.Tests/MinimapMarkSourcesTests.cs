using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// What the minimap's marks show: a portal's name and what is inside the building behind it (UIMinimapEntityProxyPortal::GetText
/// @0x141a33680, BuildFieldText @0x141a33e30), the dungeon room's icon (portal.cpp:354-383), the telescopes (BuildTelescope
/// @0x141a3df40, EnableTelescopeFrame @0x141a3a890) and the wild pets (UpdatePet @0x141a43ac0, RefreshPet @0x141a422c0).
/// </summary>
[DataFixture]
public sealed class MinimapMarkSourcesTests
{
    static readonly PerDataSet<(PackSet Packs, MovieSource Movies, MinimapIcons Icons, FieldMeta Meta)> dataBySet = new();

    static readonly MinimapInfo View = new()
    {
        FrLeft = -5000, FrRight = 5000, FrBottom = -5000, FrTop = 5000,
        ScrLeft = 0, ScrRight = 1024, ScrBottom = 1024, ScrTop = 0,
        ImgLeft = 0, ImgRight = 1024, ImgTop = 0, ImgBottom = 1024,
    };

    static (PackSet Packs, MovieSource Movies, MinimapIcons Icons, FieldMeta Meta) Data()
    {
        if (dataBySet.Value.Packs == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            var meta = FieldMeta.Load(p);
            var icons = new MinimapIcons(p, new NpcTable(p, "en"), new GameStrings(p, "en"), meta.FieldNpcs, meta.TaxiStations.Keys);
            dataBySet.Value = (p, TestData.Movies(p), icons, meta);
        }
        return dataBySet.Value;
    }

    static MinimapController New(int field = 2000062) => new()
    {
        ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 0f, false), Viewport = View, FieldId = field,
    };

    static (UiHost Host, UiModel Model) Open(MinimapController c)
    {
        var (packs, movies, _, _) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        var (_, player) = movies.Open(c.Movie, r => r.Budget = 200_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True);
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        return (host, model);
    }

    static LivePortal Portal(int id, int type, int target) =>
        new() { Id = id, Type = (byte)type, TargetMap = target, Minimap = true, Shown = true, Position = new Vec3(100, 100, 0) };

    static string Tooltip(UiHost host, MinimapController.Mark m) =>
        m.UserFunction(new object[] { "tooltip" }) is AsObject tip ? Rt.ToString(host.Get(tip, "text")) : null;

    [Test]
    [GameData]
    public void APortalToATownSaysItsNameInThePortalFormat()
    {
        var icons = Data().Icons;
        var c = New();
        var m = MinimapController.PortalMark(icons, 2000062, Portal(3, 0, 2000001));
        c.Icons = icons;
        c.Marks.Add(m);
        var (host, model) = Open(c);
        string name = icons.MapName(2000001);
        Assert.That(name, Is.Not.Empty);
        Assert.That(Tooltip(host, m), Is.EqualTo(ClientFormat.Format(model.Tables.Common("s_minimap_tooltip_portal"), name)));
    }

    /// <summary>A portal without a destination has the name stringPortal gives its (field, portal id), when there is one.</summary>
    [Test]
    [GameData]
    public void APortalWithoutADestinationHasItsOwnNameFromThePortalNames()
    {
        var (packs, _, icons, _) = Data();
        var rows = new GameStrings(packs, "en").Rows("stringportal", "v", available: true).ToList();
        foreach (var g in rows.GroupBy(v => ((int)v.Attribute("fieldID"), (int)v.Attribute("portalID"))))
        {
            var names = g.Select(v => (string)v.Attribute("name")).ToList();
            Assert.That(icons.PortalName(g.Key.Item1, 0, 0, g.Key.Item2), Is.EqualTo(names.Find(n => !GameStrings.IsUntranslated(n)) ?? names[0]));
        }
        Assert.That(icons.PortalName(2000062, 0, 0, 987654), Is.Null, "no row, no name");
        Assert.That(icons.PortalName(2000062, 2000001, 0, 987654), Is.EqualTo(icons.MapName(2000001)), "a destination's map name comes first");
    }

    /// <summary>Every building of a town whose npcs have a minimap icon: the tooltip has the building's name and one function text for
    /// each of its npcs, the drawn one first.</summary>
    [Test]
    [GameData]
    public void APortalToABuildingListsTheNpcsInside()
    {
        var (_, _, icons, meta) = Data();
        var c = New();
        c.Icons = icons;
        var (_, model) = Open(c);
        int buildings = 0, many = 0;
        foreach (int field in meta.FieldNpcs.Keys)
        {
            if (icons.Portal(2000062, field, 0, true, true) is not { PortalState: 1 } e) continue;
            buildings++;
            Assert.That(e.Npc, Is.Not.Zero, $"field {field}: drawn with an npc");
            string text = c.BuildFieldText(field, e.Npc, false);
            Assert.That(text, Does.Contain(icons.MapName(field) ?? ""), $"field {field}");
            var inside = icons.GroupNpcs(2000062, field).Where(id => icons.MinimapNpcOf(id, field) != null).ToList();
            Assert.That(inside, Does.Contain(e.Npc));
            if (inside.Count > 1) many++;
            foreach (int id in inside)
                Assert.That(text, Does.Contain(model.Tables.NpcName(id)), $"field {field} npc {id}");
        }
        TestContext.Out.WriteLine($"{buildings} buildings, {many} with more than one npc");
        Assert.That(buildings, Is.GreaterThan(0));
        Assert.That(many, Is.GreaterThan(0));
    }

    /// <summary>Every dungeon room: a dungeon portal that names it has the icon its own row asks for.</summary>
    [Test]
    [GameData]
    public void ADungeonPortalHasItsRoomsIcon()
    {
        var (packs, _, _, meta) = Data();
        var rooms = GameTables.Shared(packs, "en").DungeonRooms;
        if (rooms == null || rooms.RoomCount == 0) Assert.Ignore("no dungeon rooms in this data");
        var icons = new MinimapIcons(packs, new NpcTable(packs, "en"), new GameStrings(packs, "en"), meta.FieldNpcs, meta.TaxiStations.Keys) { DungeonRooms = () => rooms };
        int boss = 0;
        foreach (var r in rooms.RoomList)
        {
            if (r.Id < 100000) continue;
            string want = (r.IsUseBossIcon ? "boss_portal" : "dungeon") + (r.IsTimeUp != 0 ? "_special" : "");
            Assert.That(icons.PortalIcon(8, (int)r.Id), Is.EqualTo(want), $"room {r.Id}");
            if (r.IsUseBossIcon) boss++;
        }
        TestContext.Out.WriteLine($"{rooms.RoomCount} rooms, {boss} with the boss icon");
        Assert.That(icons.PortalIcon(8, 100000 + 899999), Is.EqualTo("portal"), "no such room");
        Assert.That(icons.PortalIcon(4, 0), Is.EqualTo("event_portal"));
        Assert.That(icons.PortalIcon(0, 0), Is.EqualTo("portal"));
    }

    static MinimapController.Mark Telescope(int id, HashSet<int> used) => new()
    {
        Entity = MinimapIcons.Telescope(used.Contains(id)), Position = () => new Vec3(100, 100, 0), TelescopeId = id,
        Remade = () => MinimapIcons.Telescope(used.Contains(id)),
    };

    static string Frame(UiHost host, MinimapController.Mark m) => m.Entity.Frame;

    [Test]
    [GameData]
    public void ATelescopesFirstUseLightsItsOwnMarkOnlyAndARebuiltMapKeepsIt()
    {
        var used = new HashSet<int> { 7 };
        var c = New();
        MinimapController.Mark old = Telescope(7, used), one = Telescope(8, used), two = Telescope(9, used);
        foreach (var m in new[] { old, one, two }) c.Marks.Add(m);
        var (host, _) = Open(c);
        Assert.That(new[] { old, one, two }.Select(m => Frame(host, m)), Is.EqualTo(new[] { "enabled", "disabled", "disabled" }));

        c.EnableTelescopeFrame(8, houseField: true);
        Assert.That(Frame(host, one), Is.EqualTo("disabled"), "no change in a house field");
        used.Add(8);
        c.EnableTelescopeFrame(8, houseField: false);
        Assert.That(new[] { old, one, two }.Select(m => Frame(host, m)), Is.EqualTo(new[] { "enabled", "enabled", "disabled" }));

        // another telescope used while the map was not told: the next map reads the list again
        used.Add(9);
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        Assert.That(new[] { old, one, two }.Select(m => Frame(host, m)), Is.All.EqualTo("enabled"));
    }

    /// <summary>The rows' first use experience decides which objects have the mark.</summary>
    [Test]
    [GameData]
    public void OnlyRowsWithTheTelescopeExperienceAreMarked()
    {
        var table = InteractObjectTable.Load(Data().Packs);
        var telescopes = table.Rows.Where(r => r.FirstExpTelescope).ToList();
        TestContext.Out.WriteLine($"{telescopes.Count} rows give the telescope experience");
        Assert.That(telescopes, Is.Not.Empty);
        Assert.That(telescopes, Has.All.Matches<InteractObjectRow>(MinimapIcons.TelescopeMarked));
        Assert.That(MinimapIcons.TelescopeMarked(table.Rows.First(r => !r.FirstExpTelescope)), Is.False);
        Assert.That(MinimapIcons.TelescopeMarked(null), Is.True, "an object without a row has it");
    }

    static MinimapController.Pet Pet(int id, Func<Vec3> at) => new() { ObjectId = id, Name = "pet " + id, Position = at };

    [Test]
    [GameData]
    public void AWildPetsMarkComesFollowsAndGoes()
    {
        var c = New();
        var at = new Vec3(100, 100, 0);
        c.AddPet(Pet(11, () => at));
        Assert.That(c.PetMarkShown(11), Is.Null, "no map yet");
        var (host, _) = Open(c);
        Assert.That(c.PetMarkShown(11), Is.True, "a pet that was there before the map");
        c.AddPet(Pet(12, () => new Vec3(200, 100, 0)));
        c.AddPet(Pet(12, () => default));
        Assert.That(c.Pets, Has.Count.EqualTo(2), "one mark for an object id");
        Assert.That(c.PetMarkShown(12), Is.True, "and one that came later");
        Assert.That(Rt.ToString(host.Get((AsObject)c.Pets[0].UserFunction(new object[] { "tooltip" }), "text")), Is.EqualTo("pet 11"));

        c.RemovePet(11);
        Assert.That(c.PetMarkShown(11), Is.Null);
        Assert.That(c.Pets.Single().ObjectId, Is.EqualTo(12), "the other one stays");
        c.RemovePet(11);
    }

    /// <summary>Pets that stand still add no bytes to a frame of the minimap's refresh.</summary>
    [Test]
    [GameData]
    public void StandingPetsAddNothingToAFrame()
    {
        double PerFrame(int pets)
        {
            var c = New();
            for (int i = 0; i < pets; i++) { var at = new Vec3(100 * i, 50 * i, 0); c.AddPet(Pet(100 + i, () => at)); }
            Open(c);
            ulong now = 1000;
            for (int i = 0; i < 400; i++) c.Process(now += 16);
            const int n = 4000;
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) c.Process(now += 16);
            return (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n;
        }
        double none = PerFrame(0), many = PerFrame(20);
        TestContext.Out.WriteLine($"minimap refresh: {none:F1} B/frame without pets, {many:F1} with 20");
        Assert.That(many - none, Is.LessThan(1), "bytes per frame");
    }

    [Test]
    public void ThePetPacketsKeepTheProxiesAndAFieldEntryDropsThem()
    {
        var pets = new PetProxies();
        var log = new List<string>();
        pets.Added += p => log.Add($"+{p.ObjectId}:{p.NpcId}");
        pets.Removed += id => log.Add($"-{id}");
        pets.Apply(9, 1, 60000001, 21000001, new Vec3(1, 2, 3));
        pets.Apply(9, 1, 60000001, 21000001, new Vec3(9, 9, 9));
        pets.Apply(9, 2, 0, 21000001, default);
        Assert.That(log, Is.EqualTo(new[] { "+1:21000001" }), "a second add and one without a skin make nothing");
        pets.Apply(11, 1, 0, 0, new Vec3(4, 5, 6));
        Assert.That(pets.All.Single().Position, Is.EqualTo(new Vec3(4, 5, 6)));
        pets.Apply(10, 3, 0, 0, default);
        pets.Apply(10, 1, 0, 0, default);
        Assert.That(log, Is.EqualTo(new[] { "+1:21000001", "-1" }));
        pets.Apply(9, 4, 1, 21000001, default);
        pets.Clear();
        Assert.That(pets.All, Is.Empty);
        Assert.That(log[^1], Is.EqualTo("-4"), "the map hears of it");
    }

    /// <summary>The first use of a telescope: the notice, the mark's change and the sound, once for the character, also in the next field.</summary>
    [Test]
    public void ATelescopesFirstUseIsHeardOnceOverTheFields()
    {
        var used = new HashSet<int>();
        var found = new List<int>();
        var host = new LiveInteractObjectsTests.Host { Channel = 2, FieldId = 20000062 };
        LiveInteractObjects Field()
        {
            var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(
                new InteractObjectRow { Id = 20, Type = InteractObjectMessage.KindTelescope, InteractionDistance = 200, Collection = 1 }), sharedCollectedIds: used)
            { TelescopeFound = found.Add };
            live.Attach(new[] { LiveInteractObjectsTests.XblockEntity("tel-1", 20, new Vec3(0, 0, 0)) });
            return live;
        }
        var use = new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 0, Name = "tel-1", Kind = 2 };
        var first = Field();
        first.Apply(use);
        first.Apply(use);
        Field().Apply(use);
        Assert.That(found, Is.EqualTo(new[] { 20 }));
        Assert.That(host.Notices, Has.Count.EqualTo(1));
        Assert.That(used, Is.EquivalentTo(new[] { 20 }));
    }
}
