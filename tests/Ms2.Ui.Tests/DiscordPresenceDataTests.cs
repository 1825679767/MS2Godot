using Ms2.Formats.Pack;
using Ms2.Net.Discord;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Verifies Discord Rich Presence formatting against real game tables (mapName, jobName, stringFieldEnterance,
/// DungeonRoomTable) on both KMS and GMS2 data sets without asserting language-specific strings.
/// </summary>
[DataFixture]
public class DiscordPresenceDataTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    [Test]
    [GameData]
    public void FieldAndJobFormatFromRealGameTables()
    {
        var t = Tables();
        string mapName = t.MapName(2000001);   // Tria
        string jobName = t.JobNameOrEmpty(100);   // Knight
        Assert.That(mapName, Is.Not.Null.And.Not.Empty);
        Assert.That(jobName, Is.Not.Null.And.Not.Empty);

        var shown = DiscordPresenceFormatter.Format(
            new DiscordPresenceInput(DiscordPresenceKind.Field, MapId: 2000001, MapName: mapName, Level: 50, JobName: jobName),
            1_700_000_000);
        Assert.That(shown.Details, Is.EqualTo($"In {mapName}"));
        Assert.That(shown.State, Is.EqualTo($"Lv. 50 {jobName}"));
        Assert.That(shown.StartUnixSeconds, Is.EqualTo(1_700_000_000));
        Assert.That(shown.PartySize, Is.Zero);

        var hidden = DiscordPresenceFormatter.Format(
            new DiscordPresenceInput(DiscordPresenceKind.Field, MapId: 2000001, MapName: mapName, Level: 50, JobName: jobName, HideMap: true),
            1_700_000_000);
        Assert.That(hidden.Details, Is.EqualTo("In game"));
        Assert.That(hidden.Details, Does.Not.Contain(mapName));
        Assert.That(hidden.State, Is.EqualTo($"Lv. 50 {jobName}"));
    }

    [Test]
    [GameData]
    public void DungeonRoomsFormatWithNameAndPartySize()
    {
        var t = Tables();
        var rooms = t.DungeonRooms;
        Assert.That(rooms, Is.Not.Null);

        int checkedRooms = 0;
        foreach (var room in rooms.RoomList)
        {
            string dungeonName = t.FieldEnteranceName((int)room.Id);
            if (string.IsNullOrWhiteSpace(dungeonName)) continue;

            int partySize = room.MaxUserCount > 1 ? 2 : 1;
            int partyMax = (int)room.GetMaxUserCount((uint)partySize);
            if (partyMax < partySize) partyMax = partySize;

            var act = DiscordPresenceFormatter.Format(
                new DiscordPresenceInput(
                    Kind: DiscordPresenceKind.Dungeon,
                    MapId: room.FieldIds.Count > 0 ? (int)room.FieldIds[0] : 0,
                    DungeonRoomId: (int)room.Id,
                    DungeonName: dungeonName,
                    Level: 60,
                    JobName: t.JobNameOrEmpty(300),
                    PartySize: partySize,
                    PartyMax: partyMax),
                1_700_000_500);

            Assert.That(act.Details, Does.StartWith("In dungeon "));
            Assert.That(act.Details.Length, Is.LessThanOrEqualTo(DiscordPresenceFormatter.MaxTextLength));
            Assert.That(act.PartySize, Is.EqualTo(partySize));
            Assert.That(act.PartyMax, Is.EqualTo(partyMax));
            Assert.That(act.PartyId, Is.Not.Null.And.Not.Empty);

            var hidden = DiscordPresenceFormatter.Format(
                new DiscordPresenceInput(
                    Kind: DiscordPresenceKind.Dungeon,
                    DungeonRoomId: (int)room.Id,
                    DungeonName: dungeonName,
                    Level: 60,
                    JobName: t.JobNameOrEmpty(300),
                    PartySize: partySize,
                    PartyMax: partyMax,
                    HideMap: true),
                1_700_000_500);
            Assert.That(hidden.Details, Is.EqualTo("In a dungeon"));
            checkedRooms++;
        }

        Assert.That(checkedRooms, Is.GreaterThan(0), "at least one named dungeon room exists in this data set");
    }
}
