using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GameEventTrafficOptimizerCli (gameeventcli.cpp:665-695) through CTrafficOptimizer::GetTrafficLimit
/// (trafficoptimizer.cpp:33-102).</summary>
public class TrafficOptimizerEventsTests
{
    static GameEventMessage Read(byte kind, int id, params int[] values)
    {
        var w = new ByteWriter();
        w.WriteByte(kind); w.WriteInt(2);
        w.WriteUnicodeString("TrafficOptimizer"); w.WriteInt(id);
        foreach (int v in values) w.WriteInt(v);
        w.WriteUnicodeString("CharacterCountRestricted"); w.WriteInt(id + 1); w.WriteInt(3);
        return GameEventMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    const byte Idle = TrafficOptimizerEvents.IdleStateId, Walk = 2;
    const int Town = 100, Dungeon = 200;

    static TrafficOptimizerEvents New() => new() { MapTypeOf = id => id == Dungeon ? 5 : id == Town ? 2 : null };

    [Test]
    public void TheSevenValuesAreReadAndPickTheLimitOfThePcTheMountAndTheGuide()
    {
        var m = Read(0, 7, 150, 120, 300, 40, 80, 70, 260);
        Assert.That(m.Truncated, Is.False, "the 7 values and the next event are read");
        var e = m.EventContexts.OfType<TrafficOptimizerEvent>().Single();
        Assert.That(e.Id, Is.EqualTo(7));
        Assert.That(e.Values, Is.EqualTo(new[] { 150, 120, 300, 40, 80, 70, 260 }));

        var t = New();
        Assert.That(t.PcLimit(Town, Walk), Is.EqualTo(100), "no event: every part 0, MIN_TRAFFIC");
        Assert.That(t.RideLimit(Idle), Is.EqualTo(100));
        Assert.That(t.GuideLimit(), Is.EqualTo(100));

        t.Apply(m);
        Assert.That(t.PcLimit(Dungeon, Idle), Is.EqualTo(40 + 70), "map type 5: part 3, idle: part 5 (at least 100)");
        Assert.That(t.PcLimit(Dungeon, Walk), Is.EqualTo(40 + 260), "part 3 + part 6");
        Assert.That(t.PcLimit(Town, Idle), Is.EqualTo(80 + 70), "another map type: part 4 + part 5");
        Assert.That(t.PcLimit(Town, Walk), Is.EqualTo(80 + 260));
        Assert.That(t.PcLimit(999, Walk), Is.EqualTo(80 + 260), "no field data: not a limited field");
        Assert.That(t.RideLimit(Idle), Is.EqualTo(120), "the mount idle: part 1");
        Assert.That(t.RideLimit(Walk), Is.EqualTo(300), "the mount moving: part 2");
        Assert.That(t.GuideLimit(), Is.EqualTo(150), "the guide object: part 0");

        t.Apply(Removed(8));
        Assert.That(t.GuideLimit(), Is.EqualTo(150), "removing another event leaves the values");
        t.Apply(Removed(7));
        Assert.That(t.PcLimit(Town, Walk), Is.EqualTo(100), "vfunc_6: all 7 back to 0");
        Assert.That(t.GuideLimit(), Is.EqualTo(100));

        t.Apply(Read(3, 7, 50, 0, 0, 0, 0, 0, 0));
        Assert.That(t.GuideLimit(), Is.EqualTo(100), "a part under MIN_TRAFFIC gives MIN_TRAFFIC");
        t.Clear();
        Assert.That(t.Traffic(0), Is.EqualTo(0));
    }

    /// <summary>The event our server writes (Id, guide 100, ride 100, 100, 0, linear movement 100, user sync 100, 100): the own
    /// pc's records wait 200 ms outside the limited map types and 100 ms inside them; the mount and the guide keep 100.</summary>
    [Test]
    public void TheServersEventDoublesThePcLimitOutsideTheLimitedMapTypes()
    {
        var t = New();
        t.Apply(Read(1, 10200007, 100, 100, 100, 0, 100, 100, 100));
        Assert.That(t.PcLimit(Town, Walk), Is.EqualTo(200));
        Assert.That(t.PcLimit(Town, Idle), Is.EqualTo(200));
        Assert.That(t.PcLimit(Dungeon, Walk), Is.EqualTo(100));
        Assert.That(t.RideLimit(Walk), Is.EqualTo(100));
        Assert.That(t.GuideLimit(), Is.EqualTo(100));
        Assert.That(Enumerable.Range(0, 20).Where(TrafficOptimizerEvents.LimitedMapType), Is.EqualTo(new[] { 4, 5, 9, 11, 17 }));
    }
}

/// <summary>How many fields of each set are limited map types (CFieldData::FUN_140375270: 4, 5, 9, 11, 17).</summary>
[DataFixture]
public class TrafficOptimizerFieldTests
{
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheLimitedMapTypesAreInTheFieldTable(string variable)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var x = Ms2.Formats.World.FieldData.Document(packs);
        int rows = 0, read = 0, limited = 0;
        var byType = new SortedDictionary<int, int>();
        foreach (var fd in x.Root.Elements("fieldData"))
        {
            rows++;
            if (Ms2.Formats.World.FieldData.FromEntry(packs, fd) is not { } f) continue;
            read++;
            if (!TrafficOptimizerEvents.LimitedMapType(f.MapType)) continue;
            limited++;
            byType[f.MapType] = byType.GetValueOrDefault(f.MapType) + 1;
        }
        TestContext.Out.WriteLine($"{variable}: {rows} field rows, {read} with field data, {limited} limited ({string.Join(", ", byType.Select(k => $"type {k.Key}: {k.Value}"))})");
        Assert.That(limited, Is.GreaterThan(0));
        Assert.That(limited, Is.LessThan(read));
    }
}
