using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CAddressTable's text half (addresstable.cpp:192-236, <see cref="AddressTable"/>) and its home address callers:
/// MyPC::GetHomeAddress, UIHomeInfoDialog::GetAddressText, the buddy list and the nearby tab (CProxyGameObject::FUN_1416c2600).</summary>
[DataFixture]
public class AddressTableTests
{
    const int Map = 2000062, Group = 3;
    static readonly UgcMapTable Maps = new(new Dictionary<int, XDocument>
    {
        [Map] = XDocument.Parse($"<ugcmap><group no=\"{Group}\" /></ugcmap>"),
    });
    static string Name(int id) => id == Map ? "Town" : null;
    static string Sep => AddressTable.Separator;

    static OwnHome Home(int field20, int field24, string name, long homeId = 9)
    {
        var h = new OwnHome();
        h.Apply(new ResponseCubeHomeInfo(1, 4, field20, field24, name, homeId, 0, 0, 0), 1, out _);
        return h;
    }

    /// <summary>LoadUgcMap's house info: nD (third i32) to f1b4, nE (fourth) to f1b8.</summary>
    static CubeMapInfo Cube(int third, int fourth, string name)
    {
        var c = new CubeMapInfo();
        c.Apply(new LoadUgcMap(0, 5, new UgcMapHome(1, name, "", 0, 0, 0, third, fourth, 0, 0, 0, 0, 0, 0,
            System.Array.Empty<(bool, byte)>(), System.Array.Empty<UgcMapLayout>(), System.Array.Empty<UgcMapLayout>())));
        return c;
    }

    [Test]
    public void FormatCheckedJoinsTheMapNameOnlyWhenTheMapHasTheGroup()
    {
        Assert.That(AddressTable.FormatChecked(Maps, Name, Map, Group, "Home"), Is.EqualTo("Town" + Sep + "Home"));
        Assert.That(AddressTable.FormatChecked(Maps, Name, Map, Group + 1, "Home"), Is.EqualTo("Home"));   // no such group
        Assert.That(AddressTable.FormatChecked(Maps, Name, 0, Group, "Home"), Is.EqualTo("Home"));         // (unsigned)mapID > 0
        Assert.That(AddressTable.FormatChecked(Maps, Name, 1234, Group, "Home"), Is.EqualTo("Home"));      // no ugc map
        Assert.That(AddressTable.GetTextChecked(Maps, Name, Map, Group), Is.EqualTo("Town"));
    }

    [Test]
    public void FormatBuddyDropsTheMapNameForABlockedBuddy()
    {
        Assert.That(AddressTable.FormatBuddy(new BuddyInfo { Blocked = true }, Maps, Name, Map, Group, "Home"), Is.EqualTo("Home"));
        Assert.That(AddressTable.FormatBuddy(new BuddyInfo(), Maps, Name, Map, Group, "Home"), Is.EqualTo("Town" + Sep + "Home"));
        Assert.That(AddressTable.FormatBuddy(null, Maps, Name, Map, Group, "Home"), Is.EqualTo("Town" + Sep + "Home"));
    }

    /// <summary>The global client's address of an apartment (0x14050a1a0, 0x14050aa50, 0x14050ab50): a group of sellType 2 names
    /// building and room; every other group, and Korean data (no texts given), keeps the map's name.</summary>
    [Test]
    public void AnApartmentNamesItsBuildingAndRoomOnGlobalData()
    {
        var maps = new UgcMapTable(new Dictionary<int, XDocument>
        {
            [Map] = XDocument.Parse($"<ugcmap><group no=\"{Group}\" sellType=\"2\" /><group no=\"{Group + 1}\" sellType=\"1\" /></ugcmap>"),
        });
        string Text(string key) => key == AddressTable.ApartmentAddressKey ? "{0} B{1} R{2}" : key == AddressTable.ApartmentNameKey ? "B{0} R{1} {2}" : null;
        Assert.That(AddressTable.SplitHouse(1), Is.EqualTo((1, 1)));
        Assert.That(AddressTable.SplitHouse(1000), Is.EqualTo((1, 1000)));
        Assert.That(AddressTable.SplitHouse(1001), Is.EqualTo((2, 1)));
        Assert.That(AddressTable.FormatChecked(maps, Name, Map, Group, "Home", 2003, Text), Is.EqualTo("Town B3 R3" + Sep + "Home"));
        Assert.That(AddressTable.FormatChecked(maps, Name, Map, Group + 1, "Home", 2003, Text), Is.EqualTo("Town" + Sep + "Home"), "a plot");
        Assert.That(AddressTable.FormatChecked(maps, Name, Map, Group + 2, "Home", 2003, Text), Is.EqualTo("Home"), "no such group");
        Assert.That(AddressTable.FormatChecked(maps, Name, Map, Group, "Home", 2003), Is.EqualTo("Town" + Sep + "Home"), "Korean data");
        Assert.That(AddressTable.FormatBuddy(null, maps, Name, Map, Group, "Home", 5, Text), Is.EqualTo("Town B1 R5" + Sep + "Home"));
        Assert.That(AddressTable.FormatBuddy(new BuddyInfo { Blocked = true }, maps, Name, Map, Group, "Home", 5, Text), Is.EqualTo("Home"));

        // the own home: the house number is the global 0x14's own field
        var home = new OwnHome();
        home.Apply(new ResponseCubeHomeInfo(1, 4, Map, Group, "Mine", 9, 0, 0, 0) { House = 1002 }, 1, out _);
        Assert.That(AddressTable.HomeAddress(home, maps, Name, Text), Is.EqualTo("Town B2 R2" + Sep + "Mine"));
        Assert.That(AddressTable.HomeAddress(home, maps, Name), Is.EqualTo("Town" + Sep + "Mine"));
        Assert.That(AddressTable.HomeName(home.Info, maps, Text), Is.EqualTo("B2 R2 Mine"));
        Assert.That(AddressTable.HomeName(home.Info, maps), Is.EqualTo("Mine"));

        // a nearby player: the buddy entry's number wins over the character's
        var buddy = new BuddyInfo { HomeMapId = Map, HomePlot = Group, HomeName = "Theirs", HomeApartment = 7 };
        Assert.That(AddressTable.ProxyAddress(false, "", buddy, 0, 0, "", maps, Name, 1, Text), Is.EqualTo("Town B1 R7" + Sep + "Theirs"));
        Assert.That(AddressTable.ProxyAddress(false, "", null, Map, Group, "Theirs", maps, Name, 1, Text), Is.EqualTo("Town B1 R1" + Sep + "Theirs"));

        // the home one stands in: LoadUgcMap's number, and its kind (2 = apartment) for the field's name
        var cube = Cube(Group, Map, "Visited");
        Assert.That(AddressTable.HomeInfoAddress(true, home, cube, maps, Name, Text),
            Is.EqualTo("Town B1 R5" + Sep + "Visited"));
        Assert.That(AddressTable.FieldHouseName(cube, Text), Is.EqualTo("Visited"), "kind 0");
        cube.Apply(new LoadUgcMap(0, 5, new UgcMapHome(1, "Visited", "", 2, 0, 0, Group, Map, 0, 0, 0, 0, 0, 0,
            System.Array.Empty<(bool, byte)>(), System.Array.Empty<UgcMapLayout>(), System.Array.Empty<UgcMapLayout>())));
        Assert.That(AddressTable.FieldHouseName(cube, Text), Is.EqualTo("B1 R5 Visited"));
        Assert.That(AddressTable.FieldHouseName(cube), Is.EqualTo("Visited"), "Korean data");
        Assert.That(AddressTable.FieldHouseName(null, Text), Is.EqualTo(""));
    }

    /// <summary>The global data has the two apartment texts and apartments that use them.</summary>
    [Test]
    [GameData("gms2")]
    public void TheApartmentTextsAreInTheGlobalData()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        tables ??= GameTables.Shared(packs, "en");
        Assert.That(tables.Common(AddressTable.ApartmentAddressKey), Is.Not.Null.And.Not.Empty);
        Assert.That(tables.Common(AddressTable.ApartmentNameKey), Is.Not.Null.And.Not.Empty);
        var maps = new UgcMapTable(packs);
        var found = new[] { 2000033, 2000107, 2000138, 2000139 }.SelectMany(id => Enumerable.Range(0, 200)
            .Where(g => AddressTable.IsApartment(maps, id, g)).Select(g => (id, g)).Take(1)).ToList();
        Assert.That(found, Is.Not.Empty);
        foreach (var (id, g) in found)
        {
            string text = AddressTable.GetTextChecked(maps, tables.MapName, id, g, 2003, tables.Common);
            TestContext.WriteLine($"{id} group {g}: {text}");
            Assert.That(text, Does.Contain(tables.MapName(id)).And.Contain("3").And.Not.Contain("{"), $"map {id} group {g}");
        }
    }

    [Test]
    public void HomeAddressReadsTheInfoMapAndGroup()
    {
        Assert.That(AddressTable.HomeAddress(Home(Map, Group, "Mine"), Maps, Name), Is.EqualTo("Town" + Sep + "Mine"));
        Assert.That(AddressTable.HomeAddress(Home(Map, Group, "Mine", homeId: 0), Maps, Name), Is.EqualTo(""));   // HasNoHome
        Assert.That(AddressTable.HomeAddress(new OwnHome(), Maps, Name), Is.EqualTo(""));
    }

    [Test]
    public void HomeInfoAddressTakesTheFourthFieldAsTheMap()
    {
        var cube = Cube(Group, Map, "Visited");
        var home = Home(Map, Group, "Mine");
        Assert.That(AddressTable.HomeInfoAddress(true, home, cube, Maps, Name), Is.EqualTo("Town" + Sep + "Visited"));
        // the server's order (map third, plot fourth) finds no group
        Assert.That(AddressTable.HomeInfoAddress(true, home, Cube(Map, Group, "Visited"), Maps, Name), Is.EqualTo("Visited"));
        // no local player, or no plot of one's own: the home's name
        Assert.That(AddressTable.HomeInfoAddress(false, home, cube, Maps, Name), Is.EqualTo("Visited"));
        Assert.That(AddressTable.HomeInfoAddress(true, Home(0, 0, "Mine"), cube, Maps, Name), Is.EqualTo("Visited"));
        Assert.That(AddressTable.HomeInfoAddress(true, new OwnHome(), cube, Maps, Name), Is.EqualTo("Visited"));
    }

    [Test]
    public void ProxyAddressFollowsTheBuddyEntry()
    {
        var buddy = new BuddyInfo { HomeMapId = Map, HomePlot = Group, HomeName = "Theirs" };
        Assert.That(AddressTable.ProxyAddress(true, "own", buddy, 0, 0, "", Maps, Name), Is.EqualTo("own"));
        Assert.That(AddressTable.ProxyAddress(false, "own", buddy, 0, 0, "", Maps, Name), Is.EqualTo("Town" + Sep + "Theirs"));
        // a map above 0 without the group: ""; a map of 0 or less: the home name
        Assert.That(AddressTable.ProxyAddress(false, "own", null, Map, Group + 1, "Theirs", Maps, Name), Is.EqualTo(""));
        Assert.That(AddressTable.ProxyAddress(false, "own", null, 0, 0, "Theirs", Maps, Name), Is.EqualTo("Theirs"));
        Assert.That(AddressTable.ProxyAddress(false, "own", null, -1, 0, "Theirs", Maps, Name), Is.EqualTo("Theirs"));
    }

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    [Test]
    [GameData]
    public void AHousingMapOfTheDataJoinsItsStringTableName()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        tables ??= GameTables.Shared(packs, "en");
        var maps = new UgcMapTable(packs);
        var found = packs.List("Xml")
            .Where(e => e.StartsWith("ugcmap/") && e.EndsWith(".xml"))
            .Select(e => int.TryParse(e["ugcmap/".Length..^4], out int id) ? id : 0)
            .Where(id => id > 0 && !string.IsNullOrEmpty(tables.MapName(id)))
            .SelectMany(id => Enumerable.Range(0, 32).Where(g => maps.GroupOf(id, g) != null).Select(g => (id, g)).Take(1))
            .ToList();
        Assert.That(found, Is.Not.Empty);
        foreach (var (id, g) in found)
        {
            Assert.That(AddressTable.FormatChecked(maps, tables.MapName, id, g, "x"), Is.EqualTo(tables.MapName(id) + Sep + "x"), $"map {id} group {g}");
            Assert.That(AddressTable.FormatChecked(maps, tables.MapName, id, 1000, "x"), Is.EqualTo("x"), $"map {id}");
        }
    }
}
