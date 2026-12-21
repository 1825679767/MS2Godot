using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>DungeonMissionDataTable (commonfiles/dungeonmissiondatatable.cpp, ReadFromXml @0x140318d40) and DungeonMissionData (@0x140314960, GetScore @0x140314c20).</summary>
[DataFixture]
public class DungeonMissionTableTests
{
    static DungeonMissionTable Make(string rows, Func<XElement, bool> available = null) => new(XElement.Parse("<ms2>" + rows + "</ms2>"), available);

    [Test]
    public void ARowKeepsItsBaseFieldsAndTheDefaultsOfTheRest()
    {
        var t = Make("<DungeonMission id='7' type='PlayTime' maxScore='30' applyCount='3' isPenaltyType='true'/><DungeonMission id='8' type='DeathCount'/>");
        var m = t.GetMission(7);
        Assert.That((m.Id, m.Type, m.MaxScore, m.ApplyCount, m.IsPenaltyType), Is.EqualTo((7u, "PlayTime", (short)30, (short)3, true)));
        var d = t.GetMission(8);
        Assert.That((d.MaxScore, d.ApplyCount, d.IsPenaltyType), Is.EqualTo(((short)0, (short)1, false)));
        Assert.That(t.GetMission(9), Is.Null);
    }

    [Test]
    public void ARowWithoutATypeOrWithIdZeroIsDroppedAndTheFirstRowOfAnIdStays()
    {
        var t = Make("<DungeonMission id='1' maxScore='5'/><DungeonMission id='0' type='PlayTime'/><DungeonMission id='2' type='A' maxScore='5'/><DungeonMission id='2' type='B' maxScore='9'/>");
        Assert.That(t.Count, Is.EqualTo(1));
        Assert.That(t.GetMission(2).Type, Is.EqualTo("A"));
    }

    [Test]
    public void ARowTheAvailabilityRefusesIsNotKept()
    {
        var t = Make("<DungeonMission id='1' type='A'/><DungeonMission id='2' type='A' feature='x'/>", e => e.Attribute("feature") == null);
        Assert.That(t.GetMission(1), Is.Not.Null);
        Assert.That(t.GetMission(2), Is.Null);
    }

    [Test]
    public void NoFileOrAForeignRootGivesNoRows()
    {
        Assert.That(new DungeonMissionTable(null, null).Count, Is.Zero);
        Assert.That(new DungeonMissionTable(XElement.Parse("<other><DungeonMission id='1' type='A'/></other>"), null).Count, Is.Zero);
    }

    [TestCase(false, 0, 0)]
    [TestCase(false, 1, 10)]
    [TestCase(false, 3, 30)]
    [TestCase(false, 9, 30)]
    [TestCase(false, -2, 0)]
    [TestCase(true, 0, 30)]
    [TestCase(true, 1, 20)]
    [TestCase(true, 3, 0)]
    [TestCase(true, 9, 0)]
    public void TheScoreIsTheStepsAppliedClampedToTheMaxScore(bool penalty, int count, int expected)
    {
        var t = Make($"<DungeonMission id='1' type='A' maxScore='30' applyCount='3' isPenaltyType='{penalty}'/>");
        Assert.That(t.GetMission(1).GetScore((short)count), Is.EqualTo((short)expected));
    }

    [Test]
    public void OneStepGivesTheWholeScore()
    {
        var m = Make("<DungeonMission id='1' type='A' maxScore='12'/>").GetMission(1);
        Assert.That((m.GetScore(0), m.GetScore(1), m.GetScore(5)), Is.EqualTo(((short)0, (short)12, (short)12)));
    }

    [Test]
    [GameData]
    public void TheRowsOfTheDataSetLoadWithAScoreAndAType()
    {
        var d = DataSets.Dir();
        var t = new DungeonMissionTable(new PackSet(d));
        Assert.That(t.Count, Is.GreaterThan(0));
        foreach (var m in t.All)
        {
            Assert.That(m.Id, Is.Not.Zero);
            Assert.That(m.Type, Is.Not.Empty, "mission " + m.Id);
            Assert.That(m.GetScore(m.ApplyCount), Is.EqualTo(m.IsPenaltyType ? (short)0 : m.MaxScore), "mission " + m.Id);
        }
    }

    [Test]
    [GameData]
    public void EveryMissionOfEveryRoomResolvesInTheTableWithAType()
    {
        // The whole list: DungeonRoomData.Missions() (the party missions, then the user missions) of every room names rows the table has.
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        var missions = new DungeonMissionTable(packs);
        var rooms = new DungeonRoomTable(packs, new ClientConstants(Array.Empty<KeyValuePair<string, string>>()));
        var used = new SortedSet<uint>();
        foreach (var room in rooms.RoomList)
            foreach (uint id in room.Missions()) used.Add(id);
        // the later GMS2 build gates the rooms that name missions off by feature (DungeonOpenNA1810 and others are off): the 45 rooms it loads name none.
        // Skipped there only, and only when the same table read without the feature pick still has rooms that name missions (else the reader lost them)
        if (used.Count == 0 && DataSets.IsLaterGms2Build(packs))
        {
            var unpicked = new DungeonRoomTable(file => TablePath.Resolve(packs, file) is { } entry ? Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry))?.Root : null,
                null, null, new ClientConstants(Array.Empty<KeyValuePair<string, string>>()));
            Assert.That(unpicked.RoomList.Count(r => r.HasMissions), Is.GreaterThan(0), "no room of the table names a mission: the reader lost them");
            Assert.Ignore("the rooms this data set's features load name no missions");
        }
        Assert.That(used, Is.Not.Empty, "a data set whose rooms name missions");
        var missing = used.Where(id => missions.GetMission(id) == null).ToList();
        var typeless = used.Where(id => missions.GetMission(id) is { Type: "" }).ToList();
        Assert.That(missing, Is.Empty, "mission ids a room names that the table lacks");
        Assert.That(typeless, Is.Empty, "mission rows without a type");
    }

    [Test]
    public void EachTypeReadsItsOwnValuesWithTheClientDefaults()
    {
        var t = Make(
            "<DungeonMission id='1' type='PlayTime' value1='420' value2='480'/><DungeonMission id='2' type='PlayTime'/>" +
            "<DungeonMission id='3' type='LimitUserCount'/><DungeonMission id='4' type='LimitUserCount' value1='3'/>" +
            "<DungeonMission id='5' type='KillNpc' value1='11,12,,11' value2='4'/><DungeonMission id='6' type='KillNpc' value1='7'/><DungeonMission id='7' type='KillNpc' value2='0'/>" +
            "<DungeonMission id='8' type='DamageBySkill' value1='50100394,50100405' value2='5,7'/>" +
            "<DungeonMission id='9' type='UseSkill' value1='55'/><DungeonMission id='10' type='GainBuff' value1='9,8'/>" +
            "<DungeonMission id='11' type='LastHitNpc' value1='23401071,23402071'/><DungeonMission id='12' type='UseInteractObject' value1='3'/>" +
            "<DungeonMission id='13' type='DamageToNpc' value1='1000' value2='5,6' applyCount='4'/><DungeonMission id='14' type='DamageToNpc' value1='900'/>" +
            "<DungeonMission id='15' type='DeathCount' value1='9'/>");
        Assert.That((t.GetMission(1).PlayTime1, t.GetMission(1).PlayTime2), Is.EqualTo((420, 480)));
        Assert.That((t.GetMission(2).PlayTime1, t.GetMission(2).PlayTime2), Is.EqualTo((0, 0)));
        Assert.That(t.GetMission(3).LimitUserCount, Is.EqualTo(1u), "no value1: one user");
        Assert.That(t.GetMission(4).LimitUserCount, Is.EqualTo(3u));
        Assert.That(t.GetMission(5).KillNpcIds, Is.EqualTo(new uint[] { 11, 12 }), "a set: no empty token, no repeat");
        Assert.That(t.GetMission(5).KillCount, Is.EqualTo(4u));
        Assert.That(t.GetMission(6).KillCount, Is.EqualTo(1u), "no value2: one kill");
        Assert.That((t.GetMission(5).LoadFailed, t.GetMission(7).LoadFailed, t.GetMission(7).KillCount), Is.EqualTo((false, true, 0u)), "value2 0 is the log-only failure");
        Assert.That(t.GetMission(7), Is.Not.Null, "the row is kept whatever Load returned");
        Assert.That(t.GetMission(8).DamageSkillIds, Is.EqualTo(new uint[] { 50100394, 50100405 }));
        Assert.That(t.GetMission(8).DamageSkillLevels, Is.EqualTo(new ushort[] { 5, 7 }));
        Assert.That(t.GetMission(9).UseSkillId, Is.EqualTo(55u));
        Assert.That(t.GetMission(10).GainBuffIds, Is.EqualTo(new uint[] { 8, 9 }));
        Assert.That(t.GetMission(11).LastHitNpcIds, Is.EqualTo(new uint[] { 23401071, 23402071 }));
        Assert.That(t.GetMission(12).UseInteractObject, Is.EqualTo(3));
        var d = t.GetMission(13);
        Assert.That((d.DamageTotal, d.DamagePerApply), Is.EqualTo((1000L, 250L)));
        Assert.That((d.IsDamageTarget(5), d.IsDamageTarget(9), t.GetMission(14).IsDamageTarget(9)), Is.EqualTo((true, false, true)), "no ids: any npc");
        var c = t.GetMission(15);      // no class for the type: the base class reads nothing more
        Assert.That((c.PlayTime1, c.KillNpcIds.Count, c.UseInteractObject), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>The whole list: every row of the data set, each type's values against the row's own attributes, and no attribute
    /// the loader leaves unread (the client reads only the base ones, the type's value1 and value2, and the table's feature).</summary>
    [Test]
    [GameData]
    public void EveryRowOfTheDataSetLoadsItsTypeValuesAndLeavesNoAttributeUnread()
    {
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        string entry = TablePath.Resolve(packs, "DungeonMission.xml");
        Assert.That(entry, Is.Not.Null);
        var root = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Root;
        var t = new DungeonMissionTable(packs);
        var known = new HashSet<string> { "id", "feature", "type", "maxScore", "applyCount", "isPenaltyType", "value1", "value2", "locale", "mission", "name", "notice" };
        var seenTypes = new SortedDictionary<string, int>();
        var unread = new SortedSet<string>();
        foreach (var e in root.Elements("DungeonMission"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            uint id = uint.Parse((string)e.Attribute("id"));
            var m = t.GetMission(id);
            Assert.That(m, Is.Not.Null, "row " + id);
            if (m.Type != (string)e.Attribute("type")) continue;     // a later row of the same id: the first stays
            seenTypes[m.Type] = seenTypes.GetValueOrDefault(m.Type) + 1;
            foreach (var a in e.Attributes()) if (!known.Contains(a.Name.LocalName)) unread.Add(m.Type + "." + a.Name.LocalName);
            string v1 = (string)e.Attribute("value1") ?? "", v2 = (string)e.Attribute("value2") ?? "";
            // atoi of each token: the leading digits ("20622002.4" is 20622002)
            static long N(string s) { var m = System.Text.RegularExpressions.Regex.Match(s.Trim(), @"^[+-]?\d+"); return m.Success ? long.Parse(m.Value) : 0; }
            static SortedSet<uint> Ids(string s) => new(s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => unchecked((uint)N(x))));
            foreach (var raw in new[] { v1, v2 })
                if (raw.Length > 0 && raw.Split(',', StringSplitOptions.RemoveEmptyEntries).Any(x => !System.Text.RegularExpressions.Regex.IsMatch(x.Trim(), @"^[+-]?\d+$")))
                    TestContext.Out.WriteLine($"row {id} ({m.Type}): value \"{raw}\" is not a plain number list; the client reads each token's leading digits");
            switch (m.Type)
            {
                case "PlayTime": Assert.That((m.PlayTime1, m.PlayTime2), Is.EqualTo(((int)N(v1), (int)N(v2))), "row " + id); break;
                case "KillNpc": Assert.That(m.KillNpcIds, Is.EqualTo(Ids(v1)), "row " + id); Assert.That(m.KillCount, Is.EqualTo(v2 == "" ? 1u : unchecked((uint)N(v2))), "row " + id); break;
                case "LastHitNpc": Assert.That(m.LastHitNpcIds, Is.EqualTo(Ids(v1)), "row " + id); break;
                case "GainBuff": Assert.That(m.GainBuffIds, Is.EqualTo(Ids(v1)), "row " + id); break;
                case "DamageBySkill": Assert.That(m.DamageSkillIds, Is.EqualTo(Ids(v1)), "row " + id); Assert.That(m.DamageSkillLevels.Select(x => (uint)x), Is.EqualTo(Ids(v2)), "row " + id); break;
                case "UseSkill": Assert.That(m.UseSkillId, Is.EqualTo(unchecked((uint)N(v1))), "row " + id); break;
                case "UseInteractObject": Assert.That(m.UseInteractObject, Is.EqualTo((int)N(v1)), "row " + id); break;
                case "LimitUserCount": Assert.That(m.LimitUserCount, Is.EqualTo(v1 == "" ? 1u : unchecked((uint)N(v1))), "row " + id); break;
                case "DamageToNpc": Assert.That(m.DamageTotal, Is.EqualTo(N(v1)), "row " + id); Assert.That(m.DamageNpcIds, Is.EqualTo(Ids(v2)), "row " + id); break;
            }
            Assert.That(m.LoadFailed, Is.False, "row " + id + " (type " + m.Type + ")");
        }
        TestContext.Out.WriteLine("rows by type: " + string.Join(", ", seenTypes.Select(kv => kv.Key + "=" + kv.Value)));
        Assert.That(unread, Is.Empty, "attributes of rows the loader does not read");
    }
}
