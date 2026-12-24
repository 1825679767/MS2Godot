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
            Assert.That(names, Does.Contain(icons.PortalName(g.Key.Item1, 0, 0, g.Key.Item2)));
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {rows.Count} portal name rows");
        Assert.That(icons.PortalName(2000062, 0, 0, 987654), Is.Null, "no row, no name");
        Assert.That(icons.PortalName(2000062, 2000001, 0, 987654), Is.EqualTo(icons.MapName(2000001)), "a destination's map name comes first");
    }

    /// <summary>LoadNames sets each row's key (portaltable.cpp:121): of two rows for one portal in a file the last is its name; another
    /// language only gives a name for a portal the first has none for or an untranslated marker.</summary>
    [Test]
    public void TheLastRowOfAPortalIsItsName()
    {
        static IEnumerable<System.Xml.Linq.XElement> File(string rows) => System.Xml.Linq.XElement.Parse($"<ms2>{rows}</ms2>").Elements("v");
        static string Row(int field, int portal, string name) => $"<v fieldID='{field}' portalID='{portal}' name='{name}'/>";
        const string marker = "KORFLASH_PORTAL_VALUE";
        Assert.That(GameStrings.IsUntranslated(marker), Is.True);
        var names = MinimapIcons.PortalNames(new[]
        {
            File(Row(1, 1, "old") + Row(1, 1, "new") + Row(1, 2, marker) + Row(1, 3, "real") + Row(1, 3, marker)),
            File(Row(1, 1, "other") + Row(1, 2, "filled") + Row(1, 3, "other") + Row(1, 4, "only here")),
        });
        Assert.That(names, Is.EquivalentTo(new Dictionary<(int, int), string> { [(1, 1)] = "new", [(1, 2)] = "filled", [(1, 3)] = "real", [(1, 4)] = "only here" }));
    }

    /// <summary>GetText asks the portal for its name when the tooltip is asked for (uiminimapentity.cpp:785): a new destination from the
    /// server is in the next tooltip although the mark itself did not change.</summary>
    [Test]
    [GameData]
    public void APortalsTooltipNamesTheDestinationItHasNow()
    {
        var (_, _, icons, _) = Data();
        var c = New();
        var lp = new LivePortal { Id = 7, TargetMap = 2000001, Position = new Vec3(100, 100, 0), Minimap = true, Shown = true };
        var m = MinimapController.PortalMark(icons, 2000062, lp);
        Assert.That(m.Entity.PortalState, Is.Zero, "a mark with the plain name");
        c.Marks.Add(m);
        var (host, model) = Open(c);
        string Named(int field) => ClientFormat.Format(model.Tables.Common("s_minimap_tooltip_portal"), icons.MapName(field));
        Assert.That(Tooltip(host, m), Is.EqualTo(Named(2000001)));
        lp.TargetMap = 2000023;
        Assume.That(icons.MapName(2000023), Is.Not.EqualTo(icons.MapName(2000001)).And.Not.Empty);
        c.Process(5000);
        Assert.That(Tooltip(host, m), Is.EqualTo(Named(2000023)));
    }

    static string Label(UiHost host, AsObject clip) => Rt.ToString(host.Get(clip, "currentLabel"));

    /// <summary>The own mark stops on its frame (RefreshLocalPlayer, uiminimapentity.cpp:3004: GotoAndStop): grey and without the
    /// arrow for as long as the character is dead, not only until the clip has played on into its first frame.</summary>
    [Test]
    [GameData]
    public void TheOwnMarkStaysDeadUntilTheRevival()
    {
        bool dead = false;
        var c = New();
        c.LocalPlayer = () => (default, 0f, dead);
        var (host, _) = Open(c);
        ulong now = 1000;
        void Round() { for (int i = 0; i < 30; i++) { c.Process(now); host.Player.Tick(); now += 60; } }
        Round();
        var clip = c.PlayerClip;
        bool Arrow() => Rt.ToBoolean(host.Get(host.Get(clip, "m_arrow"), "visible"));
        Assert.That((Label(host, clip), Arrow()), Is.EqualTo(("idle", true)));
        dead = true;
        Round();
        Assert.That((Label(host, clip), Arrow()), Is.EqualTo(("die", false)));
        dead = false;
        Round();
        Assert.That((Label(host, clip), Arrow()), Is.EqualTo(("idle", true)));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>A boss that died has its mark on the die label's frame and there it stops (RefreshNpc @0x141a43760,
    /// uiminimapentity.cpp:3073: GotoAndStop), for each of the three boss marks.</summary>
    [Test]
    [GameData]
    public void ADeadBossKeepsItsDeadMark()
    {
        var (packs, _, _, _) = Data();
        var rows = new NpcTable(packs, "en").Rows.GroupBy(r => MinimapIcons.Npc(r).Icon).ToDictionary(g => g.Key ?? "", g => g.First());
        var c = New();
        var (host, _) = Open(c);
        var dead = new HashSet<string>();
        int id = 5;
        foreach (string icon in new[] { "boss", "elite_boss", "event_boss" })
            if (rows.TryGetValue(icon, out var row))
                c.AddNpc(new MinimapController.Npc { ObjectId = id++, Row = row, Position = () => default, Dead = () => dead.Contains(icon) });
        Assert.That(c.Npcs, Is.Not.Empty);
        ulong now = 1000;
        void Round() { for (int i = 0; i < 120; i++) { c.Process(now); host.Player.Tick(); now += 60; } }
        Round();
        foreach (var n in c.Npcs) Assert.That(Label(host, n.Clip), Is.Not.EqualTo("die"), n.Icon);
        foreach (var n in c.Npcs) dead.Add(n.Icon);
        for (int i = 0; i < 4; i++) { c.Process(now); now += 60; }
        var frames = c.Npcs.Select(n => Rt.ToInt32(host.Get(n.Clip, "currentFrame"))).ToList();
        Round();
        Assert.That(c.Npcs.Select(n => Rt.ToInt32(host.Get(n.Clip, "currentFrame"))), Is.EqualTo(frames), "the clip stops on the frame");
        foreach (var n in c.Npcs) Assert.That((n.Icon, Label(host, n.Clip), Rt.ToBoolean(host.Get(n.Clip, "visible"))), Is.EqualTo((n.Icon, "die", true)));
        TestContext.Out.WriteLine(string.Join(", ", c.Npcs.Select(n => $"{n.Icon} {n.Row.Id}")));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>A living boss that a quest targets: the Korean client gives it the quest target's mark, the global one (its
    /// 0x140df46c0) leaves it the boss mark.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void OnlyTheKoreanClientMarksALivingBossAsQuestTarget(bool global)
    {
        var rows = new NpcTable(Data().Packs, "en").Rows;
        var boss = rows.First(r => MinimapIcons.Npc(r) is { Visible: true, Icon: "boss" });
        var other = rows.First(r => MinimapIcons.Npc(r) is { Visible: true, Icon: not ("boss" or "elite_boss" or "event_boss") });
        var c = New();
        c.Gms2 = global;
        c.QuestTargetNpc = _ => true;
        var (host, _) = Open(c);
        c.AddNpc(new MinimapController.Npc { ObjectId = 5, Row = boss, Position = () => default, Dead = () => false });
        c.AddNpc(new MinimapController.Npc { ObjectId = 6, Row = other, Position = () => default, Dead = () => false });
        ulong now = 1000;
        for (int i = 0; i < 120; i++) { c.Process(now); host.Player.Tick(); now += 60; }
        Assert.That(c.Npcs.Select(n => n.Icon), Is.EqualTo(new[] { global ? "boss" : "quest_target_monster", "quest_target_monster" }));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>The Korean client hides the mark of a dead monster that is no boss; the global one (its 0x140df46c0) leaves it
    /// until the monster is gone.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void ADeadMonstersMarkStaysOnlyInTheGlobalClient(bool global)
    {
        var row = new NpcTable(Data().Packs, "en").Rows.First(r => MinimapIcons.Npc(r) is { Visible: true, Icon: not ("boss" or "elite_boss" or "event_boss") });
        var c = New();
        c.Gms2 = global;
        var (host, _) = Open(c);
        bool dead = false;
        c.AddNpc(new MinimapController.Npc { ObjectId = 5, Row = row, Position = () => default, Dead = () => dead });
        ulong now = 1000;
        void Round() { for (int i = 0; i < 120; i++) { c.Process(now); host.Player.Tick(); now += 60; } }
        Round();
        Assert.That(c.Npcs[0].Visible, Is.True);
        dead = true;
        Round();
        Assert.That(c.Npcs[0].Visible, Is.EqualTo(global));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>The global client's marks of the apartment buildings (its 0x140deebf0): a sale post of a group sold as an apartment whose
    /// house mark is not hidden, the last post of a group, the icon by the contract's currency, the field's name as tooltip.</summary>
    [Test]
    [GameData("gms2")]
    public void TheApartmentBuildingsAreOnTheGlobalMinimap()
    {
        static FieldEntity Post(int group, float x)
        {
            var raw = new XEntity { ModelName = "MS2SalePost" };
            raw.Props["CubeSalableGroup"] = group.ToString(System.Globalization.CultureInfo.InvariantCulture);
            raw.Props["Position"] = $"{x}, 0, 0";
            return new FieldEntity { Raw = raw, Flat = new FlatModel { Name = "MS2SalePost" } };
        }
        static UgcMapTable.UgcGroup Group(int sellType, int item, bool hidden = false) =>
            new(false, 0, Array.Empty<int>()) { SellType = sellType, ContractPriceItemCode = item, HideEmoticon = hidden };
        var groups = new Dictionary<int, UgcMapTable.UgcGroup>
        {
            [1] = Group(2, 90000001), [2] = Group(2, 90000004), [3] = Group(1, 90000001), [4] = Group(2, 90000001, hidden: true),
        };
        var posts = new[] { Post(2, 200), Post(1, 100), Post(3, 300), Post(4, 400), Post(5, 500), Post(1, 150) };
        var marks = MinimapController.ApartmentMarks(posts, g => groups.GetValueOrDefault(g), "the field").ToList();
        Assert.That(marks.Select(m => (m.Entity.Icon, m.Entity.Layer, m.GroupType, m.Position().X)),
            Is.EqualTo(new[] { ("apartment", "apartment", 5, 150f), ("apartment_merat", "apartment", 5, 200f) }));

        var c = New();
        c.Marks.AddRange(marks);
        var (host, _) = Open(c);
        foreach (var m in marks)
        {
            Assert.That(m.Clip, Is.Not.Null, m.Entity.Icon);
            Assert.That(m.Clip.Class.Name, Does.EndWith("minimap_entity_" + m.Entity.Icon), "the global movie has the icon");
            Assert.That(Tooltip(host, m), Is.EqualTo("the field"));
        }
        Assert.That(host.RT.Errors, Is.Empty);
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

    static MinimapController.Pet Pet(int id, Func<Vec3> at) => new() { ObjectId = id, Position = at };

    [Test]
    [GameData]
    public void AWildPetsMarkComesFollowsAndGoes()
    {
        var c = New();
        var at = new Vec3(100, 100, 0);
        c.AddPet(Pet(11, () => at));
        Assert.That(c.PetMarkShown(11), Is.Null, "no map yet");
        Open(c);
        Assert.That(c.PetMarkShown(11), Is.True, "a pet that was there before the map");
        c.AddPet(Pet(12, () => new Vec3(200, 100, 0)));
        c.AddPet(Pet(12, () => default));
        Assert.That(c.Pets, Has.Count.EqualTo(2), "one mark for an object id");
        Assert.That(c.PetMarkShown(12), Is.True, "and one that came later");
        Assert.That(c.Pets[0].UserFunction(new object[] { "tooltip" }), Is.Null, "a pet's proxy has no name, so there is no tooltip");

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
        Assert.That(log, Is.EqualTo(new[] { "+1:21000001", "-1", "+1:21000001" }), "a second add replaces the first, one without a skin makes nothing");
        Assert.That(pets.All.Single().Position, Is.EqualTo(new Vec3(9, 9, 9)));
        log.Clear();
        pets.Apply(11, 1, 0, 0, new Vec3(4, 5, 6));
        Assert.That(pets.All.Single().Position, Is.EqualTo(new Vec3(4, 5, 6)));
        pets.Apply(10, 3, 0, 0, default);
        pets.Apply(10, 1, 0, 0, default);
        Assert.That(log, Is.EqualTo(new[] { "-1" }));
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
