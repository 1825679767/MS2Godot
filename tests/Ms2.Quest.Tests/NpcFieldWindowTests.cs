using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// The time windows of an npc's fields (CFieldMetaTable::FUN_1406fbb50, fieldmetatable.cpp:580): a timed npc is in its field from the
/// first to the last second of the window, on the server's clock and zone. Before, the live state called every timed npc away.
/// </summary>
[DataFixture]
public class NpcFieldWindowTests
{
    const string Xml = @"<ms2><npc id=""11""><field id=""1"" startTime=""2021-12-16-00-00"" endTime=""2021-12-17-23-59-59""/><field id=""2""/>
<field id=""3"" startTime=""2021-02-31-00-00"" endTime=""3001-01-01-00-00""/><field id=""4"" startTime=""1960-01-01"" endTime=""2021-01-01""/>
<field id=""5"" startTime=""2020-01-01"" endTime=""2020-01-02""/><field id=""5"" startTime=""2022-01-01"" endTime=""2022-01-02""/>
<field id=""6"" startTime=""2020-13-01"" endTime=""2020-01-02""/></npc></ms2>";

    static long Utc(int y, int m, int d, int h = 0, int mi = 0, int s = 0) => new DateTimeOffset(y, m, d, h, mi, s, TimeSpan.Zero).ToUnixTimeSeconds();

    [Test]
    public void TheWindowHoldsItsFirstAndLastSecondInTheServersZone([Values(0, -32400, 28800)] int zone)
    {
        var meta = FieldMeta.Parse(Xml);
        long start = Utc(2021, 12, 16) + zone, end = Utc(2021, 12, 17, 23, 59, 59) + zone;
        bool Open(long t) => meta.NpcFieldOpen(11, 1, t, zone);
        Assert.That(new[] { Open(start - 1), Open(start), Open(end), Open(end + 1) }, Is.EqualTo(new[] { false, true, true, false }));
        Assert.That(meta.NpcWindowStamp(start, zone), Is.EqualTo(meta.NpcWindowStamp(start - 1, zone) + 1));
        Assert.That(meta.NpcWindowStamp(end, zone), Is.EqualTo(meta.NpcWindowStamp(start, zone)));
        Assert.That(meta.NpcWindowStamp(end + 1, zone), Is.EqualTo(meta.NpcWindowStamp(end, zone) + 1));
    }

    [Test]
    public void OddWindowsAreReadAsTheClientReadsThem()
    {
        var meta = FieldMeta.Parse(Xml);
        bool Open(int field, long t) => meta.NpcFieldOpen(11, field, t, 0);
        Assert.That(Open(2, 0), Is.True, "no window");
        Assert.That(Open(6, 0), Is.True, "a window that does not parse is none");
        Assert.That(Open(99, 0), Is.True, "an unknown pair");
        // a year after 3000 has no time (-1): the window never opens
        Assert.That(Open(3, Utc(2021, 3, 3)), Is.False);
        Assert.That(meta.NpcFieldTimes[(11, 3)].Start, Is.EqualTo(Utc(2021, 3, 3)), "the 31st of a 28 day month runs on");
        Assert.That(Open(4, Utc(2020, 6, 1)), Is.True, "a start before 1970");
        Assert.That(Open(5, Utc(2020, 1, 1)), Is.False, "the later line of the pair replaced the first");
        Assert.That(Open(5, Utc(2022, 1, 1)), Is.True);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryTimedNpcOfTheTableIsThereExactlyInsideItsWindow(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var meta = FieldMeta.Load(packs);
        Assert.That(meta.NpcFieldTimes.Keys, Is.EquivalentTo(meta.TimedNpcFields));
        Assert.That(meta.NpcFieldTimes, Is.Not.Empty);
        foreach (var ((npc, field), (start, end)) in meta.NpcFieldTimes)
        {
            Assert.That(end, Is.GreaterThan(start), $"{npc} in {field}");
            Assert.That(meta.NpcFieldOpen(npc, field, start - 1, 0), Is.False, $"{npc} in {field} before");
            Assert.That(meta.NpcFieldOpen(npc, field, start, 0), Is.True, $"{npc} in {field} first second");
            Assert.That(meta.NpcFieldOpen(npc, field, end, 0), Is.True, $"{npc} in {field} last second");
            Assert.That(meta.NpcFieldOpen(npc, field, end + 1, 0), Is.False, $"{npc} in {field} after");
        }
        int open = meta.NpcFieldTimes.Count(w => meta.NpcFieldOpen(w.Key.Npc, w.Key.Field, Utc(2026, 12, 22), 0));
        TestContext.Out.WriteLine($"{env}: {meta.NpcFieldTimes.Count} timed pairs, {open} open on 2026-12-22");
    }

    /// <summary>The live quest state asks the table at its own time: open now, shut once the window is over.</summary>
    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void TheLiveStateHasATimedNpcInItsOpenWindow(string env, string region)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var meta = FieldMeta.Parse(@"<ms2><npc id=""11""><field id=""1"" startTime=""2021-12-16-00-00"" endTime=""2999-12-31-23-59-59""/>
<field id=""2"" startTime=""2018-12-16-00-00"" endTime=""2019-12-31-23-59-59""/></npc></ms2>");
        var state = new LiveQuestState(new QuestBook(), table, null, 1, 30, 2000001, null) { MetaSource = () => meta };
        Assert.That(state.NpcFieldOpen(11, 1), Is.True);
        Assert.That(state.NpcFieldOpen(11, 2), Is.False);
        Assert.That(new LiveQuestState(new QuestBook(), table, null, 1, 30, 2000001, null).NpcFieldOpen(11, 1), Is.False, "no table given");
    }
}
