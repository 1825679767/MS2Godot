using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using System.Xml.Linq;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GameEventLobbyMap (gameeventlobbymap.cpp:86) through CGameRule m_lobbyMap and CSceneStateMulti::GetLobbyMap (scenestatemulti.cpp:828).</summary>
public class LobbyMapEventsTests
{
    static GameEventMessage Read(byte kind, params (string Name, int Id, int Map)[] events)
    {
        var w = new ByteWriter();
        w.WriteByte(kind); w.WriteInt(events.Length);
        foreach (var (name, id, map) in events) { w.WriteUnicodeString(name); w.WriteInt(id); w.WriteInt(map); }
        return GameEventMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    /// <summary>GameEventCharacterCountRestricted (gameeventlobbymap.cpp:155-191): OnStart sets the limit when it is not 0, the event's
    /// end takes it away.</summary>
    [Test]
    public void TheCharacterCountEventSetsTheLimitUntilItEnds()
    {
        var count = new CharacterCountEvents();
        Assert.That(count.Limit, Is.Null);
        count.Apply(Read(0, ("LobbyMap", 7, 2000270), ("CharacterCountRestricted", 8, 3)));
        Assert.That(count.Limit, Is.EqualTo(3));
        count.Apply(Read(1, ("CharacterCountRestricted", 9, 0)));
        Assert.That(count.Limit, Is.EqualTo(3), "0 sets nothing");
        count.Apply(Removed(7));
        Assert.That(count.Limit, Is.EqualTo(3), "another event's end");
        count.Apply(Removed(8));
        Assert.That(count.Limit, Is.Null);
        count.Apply(Read(1, ("CharacterCountRestricted", 8, 4)));
        count.Clear();
        Assert.That(count.Limit, Is.Null, "a new login");
    }

    [Test]
    public void TheLobbyMapEventsMapIsReadAndTheLastStartOrStopWins()
    {
        // vfunc_4 reads the id and m_mapId; the parse keeps the map (it was read and dropped)
        var load = Read(0, ("LobbyMap", 7, 2000270), ("CharacterCountRestricted", 8, 3));
        Assert.That(load.Truncated, Is.False);
        Assert.That(load.EventContexts.OfType<LobbyMapEvent>().ToArray(), Is.EqualTo(new[] { new LobbyMapEvent(7, 2000270) }));

        var lobby = new LobbyMapEvents();
        int changes = 0;
        lobby.Changed += () => changes++;
        lobby.Apply(load);
        Assert.That(lobby.Map, Is.EqualTo(2000270), "OnStart: SetLobbyMap(m_mapId)");
        Assert.That(changes, Is.EqualTo(0), "kind 0 (Packet0) adds without a notice");

        lobby.Apply(Read(1, ("LobbyMap", 7, 2000999)));
        Assert.That(lobby.Map, Is.EqualTo(2000270), "an id the manager holds is not added again (no OnStart)");
        Assert.That(changes, Is.EqualTo(0));

        lobby.Apply(Read(1, ("LobbyMap", 9, 2000300)));
        Assert.That(lobby.Map, Is.EqualTo(2000300), "the last OnStart wins");
        Assert.That(changes, Is.EqualTo(1), "kind 1 notifies: OnGameEventChanged enters the mode again");

        lobby.Apply(Removed(8));
        Assert.That(lobby.Map, Is.EqualTo(2000300), "removing another event leaves the lobby map");
        Assert.That(changes, Is.EqualTo(1));

        lobby.Apply(Removed(7));
        Assert.That(lobby.Map, Is.EqualTo(0), "vfunc_6: SetLobbyMap(0), even while the other lobby event runs");
        Assert.That(changes, Is.EqualTo(2));

        lobby.Apply(Read(3, ("LobbyMap", 9, 2000400)));
        Assert.That(lobby.Map, Is.EqualTo(2000400), "Update: the old event stops, the new one starts");
        Assert.That(changes, Is.EqualTo(3));

        lobby.Apply(Read(3, ("CharacterCountRestricted", 9, 5)));
        Assert.That(lobby.Map, Is.EqualTo(0), "an update to another class stops the lobby map");

        lobby.Apply(Read(3, ("LobbyMap", 11, 2000500)));
        Assert.That(lobby.Map, Is.EqualTo(2000500), "an update of an id not held starts the event");

        lobby.Clear();
        Assert.That(lobby.Map, Is.EqualTo(0));
    }

    [Test]
    public void TheBirthdayFieldComesFirstInTheMonthOfTheSyncWorldTime()
    {
        var lobby = new LobbyMapEvents();
        lobby.Apply(Read(0, ("LobbyMap", 1, 2000270)));
        long now = new DateTimeOffset(2026, 5, 20, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() + MsTime.CalcZoneOffset;
        Assert.That(lobby.GetLobbyMap(now, 19), Is.EqualTo(2000270), "no SyncWorld time: the event's map");

        lobby.SyncTime = new DateTimeOffset(2026, 5, 2, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() + MsTime.CalcZoneOffset;
        Assert.That(lobby.IsServerTimeSameMonth(now), Is.True);
        Assert.That(lobby.GetLobbyMap(now, 19), Is.EqualTo(19), "same month: the birthday field");

        lobby.SyncTime = new DateTimeOffset(2026, 4, 30, 23, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() + MsTime.CalcZoneOffset;
        Assert.That(lobby.GetLobbyMap(now, 19), Is.EqualTo(2000270), "another month: the event's map");

        lobby.Apply(Removed(1));
        Assert.That(lobby.GetLobbyMap(now, 19), Is.EqualTo(0), "no event, another month: 0, the scene takes the job's map");
    }
}

/// <summary>The birthday field GetLobbyMap loads (Constants BirthdayFieldID, constantsblocks.cpp:1546, default 19) in each data set.
/// GMS2 has its block (Character_Birthday); the restored KMS set keeps the field row without an environment, so the scenes take
/// the job's map there.</summary>
[DataFixture]
public class LobbyMapBirthdayFieldTests
{
    [GameData]
    [DataCase("MS2_DATA", false)]
    [DataCase("MS2_GMS2_DATA", true)]
    public void TheBirthdayFieldRowIsThereAndHasABlockWhereTheSetKeepsIt(string variable, bool hasBlock)
    {
        var packs = TestData.Packs(hasBlock ? DataSets.Dir() : RcGap.KmsData());
        int id = FeatureElements.Constants(packs).Int("BirthdayFieldID", 19);
        var x = packs.Exists("Xml", "table/fielddata.xml") ? Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/fielddata.xml")) : Ms2.Formats.World.FieldData.Document(packs);
        var fd = x?.Root.Elements("fieldData").FirstOrDefault(e => (int?)e.Attribute("id") == id);
        string block = (string)Ms2.Formats.World.FieldData.SelectedEnvironment(packs, fd)?.Element("xblock")?.Attribute("name");
        TestContext.Out.WriteLine($"{variable}: BirthdayFieldID {id}, row {fd != null}, xblock {block ?? "(none)"}");
        Assert.That(fd, Is.Not.Null, $"no field row {id}");
        Assert.That(!string.IsNullOrEmpty(block), Is.EqualTo(hasBlock), $"field {id} block {block}");
    }
}
