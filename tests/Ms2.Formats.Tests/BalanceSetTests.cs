using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The connected server's numbers (server extension BalanceTables): the set's bytes, what is refused, and the tables of
/// Ms2.Formats with the numbers over their own.</summary>
public class BalanceSetTests
{
    static BalanceSet Unpack(byte[] raw) => BalanceSet.Unpack(BalanceBytes.Hash(raw), raw.Length, BalanceBytes.Deflate(raw));

    [Test]
    public void ASetReadsItsTextsAndRows()
    {
        var set = Unpack(new BalanceBytes().Text("TradeMaxMeso", "5000").Text("autoaction/AutoFishing/1", "60,45,100000")
            .Row(BalanceSection.NextExp, 1, 300).Row(BalanceSection.NextExp, 2, long.MaxValue)
            .Row(BalanceSection.VipGoods, -5, 720, 990, 890, 1, -1).Raw());
        Assert.That(set.Constants["trademaxmeso"], Is.EqualTo("5000"), "a key in any case");
        Assert.That(set.Constants, Has.Count.EqualTo(1), "a price is no constant");
        Assert.That(set.AutoAction("AutoFishing", 1), Is.EqualTo(new long[] { 60, 45, 100000 }));
        Assert.That(set.AutoAction("AutoFishing", 2), Is.Null);
        Assert.That(set.Row(BalanceSection.NextExp, 2, 1), Is.EqualTo(new[] { long.MaxValue }));
        Assert.That(set.Row(BalanceSection.VipGoods, -5, 5), Is.EqualTo(new long[] { 720, 990, 890, 1, -1 }));
        Assert.That(set.Row(BalanceSection.VipGoods, -5, 6), Is.Null, "fewer fields than the reader needs");
        Assert.That(set.Section(BalanceSection.Recipe), Is.Empty);
    }

    [Test]
    public void SectionsAndFieldsOfALaterServerAreSkipped()
    {
        var set = Unpack(new BalanceBytes().Row(200, 1, 2, 3).Row(BalanceSection.NextExp, 1, 300, 77).Raw());
        Assert.That(set.Row(BalanceSection.NextExp, 1, 1)[0], Is.EqualTo(300));
    }

    [Test]
    public void OnlyNumbersAreTakenAsConstants()
    {
        var set = new BalanceBytes().Text("A", "../x").Text("B", "http://x").Text("C", "").Text("D", "-1.5").Text("E", "1,2").Set();
        Assert.That(set.Constants.Keys, Is.EqualTo(new[] { "D" }));
    }

    // the meso market offers the amounts up to the first missing key, so a server with fewer has to say how many
    [Test]
    public void AServerCanHaveFewerOfANumberedList()
    {
        var set = new BalanceBytes().Text("List0", "5").Text("count/List", "2").Text("count/Other", "-1").Text("count/", "0").Set();
        Assert.That(new[] { "List0", "list1", "List2", "list10", "List", "ListName", "Other0", "0" }.Where(set.IsPastCount), Is.EqualTo(new[] { "List2", "list10" }));
        Assert.That(set.Constants.Keys, Is.EqualTo(new[] { "List0" }), "a count is no constant");
        Assert.That(new BalanceBytes().Text("count/List", "0").Set().IsPastCount("List0"));
        Assert.That(BalanceSet.Empty.IsPastCount("List0"), Is.False);
    }

    [Test]
    public void AFactorIsTheServersWhenItSentOne()
    {
        var set = new BalanceBytes().Row(BalanceSection.Factor, 3001, BitConverter.SingleToInt32Bits(0.25f)).Row(BalanceSection.Factor, 5004, 0).Set();
        Assert.That((set.Factor(3, 1, 0.5f), set.Factor(5, 4, 1f), set.Factor(3, 2, 0.5f)), Is.EqualTo((0.25f, 0f, 0.5f)));
        Assert.That(BalanceSet.Empty.Factor(3, 1, 0.5f), Is.EqualTo(0.5f));
    }

    [Test]
    public void AnythingThatIsNotTheNamedSetIsRefused()
    {
        var raw = new BalanceBytes().Row(BalanceSection.NextExp, 1, 300).Raw();
        var packed = BalanceBytes.Deflate(raw);
        var hash = BalanceBytes.Hash(raw);
        void Refused(byte[] name, int size, byte[] bytes, string why) =>
            Assert.That(() => BalanceSet.Unpack(name, size, bytes), Throws.InstanceOf<InvalidDataException>(), why);
        Refused(BalanceBytes.Hash(packed), raw.Length, packed, "another hash");
        Refused(hash, raw.Length - 1, packed, "longer than it says");
        Refused(hash, raw.Length + 1, packed, "shorter than it says");
        Refused(hash, 0, packed, "no size");
        Refused(hash, BalanceSet.MaxRaw + 1, packed, "too large");
        Refused(hash, raw.Length, new byte[BalanceSet.MaxDeflated + 1], "too large packed");
    }

    [Test]
    public void BytesThatDoNotReadAreRefused()
    {
        var bytes = new BalanceBytes().Text("A", "1").Row(BalanceSection.NextExp, 1, 300);
        var raw = bytes.Raw();
        Assert.That(() => BalanceSet.Read(bytes.Raw(version: 2)), Throws.InstanceOf<InvalidDataException>(), "a later version");
        Assert.That(() => BalanceSet.Read(raw.Append((byte)0).ToArray()), Throws.InstanceOf<InvalidDataException>(), "bytes after it");
        for (int cut = 0; cut < raw.Length; cut++)
            Assert.That(() => BalanceSet.Read(raw[..cut]), Throws.InstanceOf<InvalidDataException>(), $"cut at {cut}");
        Assert.That(() => BalanceSet.Read(new byte[] { 1, 0xFF, 0xFF, 0xFF, 0xFF, 0x0F }), Throws.InstanceOf<InvalidDataException>(), "a count past the limit");
    }

    [Test]
    public void AViewFollowsTheOverlayAndComesBack()
    {
        var overlay = new BalanceOverlay();
        int made = 0;
        var view = new BalanceView<string>(overlay, set => { made++; return set.IsEmpty ? "own" : "server"; });
        Assert.That((view.Value, view.Value, made), Is.EqualTo(("own", "own", 1)));
        overlay.Set(new BalanceBytes().Text("A", "1").Set());
        Assert.That((view.Value, view.Value, made), Is.EqualTo(("server", "server", 2)));
        overlay.Clear();
        Assert.That(view.Value, Is.EqualTo("own"));
    }

    [Test]
    public void TheGuildTablesShowTheServersNumbers()
    {
        static XDocument Doc(string rows) => XDocument.Parse("<ms2>" + rows + "</ms2>");
        var overlay = new BalanceBytes().Row(BalanceSection.GuildBuff, 2001, 3, 500, 6000, 30, 60).Row(BalanceSection.GuildBuff, 9001, 1, 1, 1, 1, 1)
            .Row(BalanceSection.GuildHouse, 1004, 5, 70000, 8000).Row(BalanceSection.GuildNpc, 3001, 2, 3, 40000).Overlay();
        var skills = new GuildSkillTable(Doc("<guildBuff id='2' level='1' duration='3' upgradeCost='50' cost='7' functionName='f'/><guildBuff id='2' level='2' upgradeCost='90'/>"), null, overlay);
        var houses = new GuildHouseTable(Doc("<guildHouse level='1' theme='4' areaSize='9' upgradeCost='1' upgradeReqGuildLevel='1' rethemeCost='1'/>"), null, overlay);
        var s = skills.Get(2, 1);
        Assert.That((s.RequireLevel, s.Cost, s.UpgradeCost, s.Duration, s.Cooltime, s.FunctionName), Is.EqualTo((3, 500, 6000, 1800, 3600, "f")));
        Assert.That(skills.Get(2, 2).UpgradeCost, Is.EqualTo(90), "a row the server did not send");
        Assert.That(skills.Get(9, 1), Is.Null, "a row only the server has");
        var h = houses.Get(1, 4);
        Assert.That((h.UpgradeReqGuildLevel, h.UpgradeCost, h.RethemeCost, h.AreaSize), Is.EqualTo((5, 70000, 8000, 9)));
        Assert.That(overlay.Current.Compared["GuildBuff"], Is.EqualTo((1, 1)));
        Assert.That(overlay.Current.Compared["GuildHouse"], Is.EqualTo((1, 1)));
        overlay.Clear();
        Assert.That((skills.Get(2, 1).Cost, houses.Get(1, 4).UpgradeCost), Is.EqualTo((7, 1)));
    }

    static long[] Room(long gear, long level, long exp = 1000) =>
        new[] { 3, 2, exp, BitConverter.SingleToInt32Bits(1.5f), 2000, 600, 1, 4, gear, level, 5, 4 };

    static DungeonRoomTable Rooms(BalanceOverlay overlay, params (string, string)[] constants) => new(
        f => f != "DungeonRoom.xml" ? null : XElement.Parse("<ms2><dungeonRoom dungeonRoomID='1' groupType='1' gearScore='100' limitPlayerLevel='10'/>" +
            "<dungeonRoom dungeonRoomID='2' groupType='1' gearScore='200' limitPlayerLevel='20'/></ms2>"), null, null,
        new ClientConstants(constants.Select(c => new KeyValuePair<string, string>(c.Item1, c.Item2))), overlay);

    [Test]
    public void ADungeonRoomShowsTheServersNumbersAndTheListsAreSortedByThem()
    {
        var overlay = new BalanceOverlay();
        var t = Rooms(overlay);
        var before = t.GetGroupRooms(1).Select(r => r.Id).ToArray();
        // room 1 now asks for more than room 2, and the other way round
        overlay.Set(new BalanceBytes().Row(BalanceSection.Dungeon, 1, Room(200, 20)).Row(BalanceSection.Dungeon, 2, Room(100, 10)).Set());
        var r = t.GetRoom(1);
        Assert.That((r.RewardCount, r.SubRewardCount, r.RewardExp, r.RewardExpRate, r.RewardMeso), Is.EqualTo((3u, 2u, 1000L, 1.5f, 2000L)));
        Assert.That((r.DurationSeconds, r.MinUserCount, r.MaxUserCount, r.GearScore, (int)r.LimitPlayerLevel), Is.EqualTo((600, 1u, 4u, 200u, 20)));
        Assert.That(t.GetGroupRooms(1).Select(x => x.Id), Is.EqualTo(before.Reverse()));
        Assert.That(t.GetGroupRooms(1).Single(x => x.Id == 1), Is.SameAs(r));
        Assert.That(t.RoomList, Has.Count.EqualTo(2));
        overlay.Clear();
        Assert.That(t.GetGroupRooms(1).Select(x => x.Id), Is.EqualTo(before));
        Assert.That(t.GetRoom(1).GearScore, Is.EqualTo(100u));
    }

    [Test]
    public void ARoomIsForPartiesByTheServersLevel()
    {
        var overlay = new BalanceBytes().Row(BalanceSection.Dungeon, 1, Room(100, 50)).Overlay();
        var t = Rooms(overlay, ("DisableSoloPlayHighLevelDungeon", "1"));
        Assert.That((t.GetRoom(1).IsPartyOnly, t.GetRoom(2).IsPartyOnly), Is.EqualTo((true, false)));
        overlay.Clear();
        Assert.That(t.GetRoom(1).IsPartyOnly, Is.False);
    }
}
