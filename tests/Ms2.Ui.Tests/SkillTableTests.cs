using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The skill window's tables and read code: JobTable, SkillDataTable, JobSystem, CSkillPointSimulator, and the 0x44 / 0x10C
/// packets. The table tests need MS2_DATA; the rest run on hand-made rows.</summary>
[DataFixture]
public class SkillTableTests
{
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (tables != null) return tables;
        var d = DataSets.Dir();
        var p = packs = new PackSet(d);
        gms2 = JobTable.IsCodeShape(GameStrings.Parse(p.Read("Xml", "table/job.xml")).Root);
        return tables = GameTables.Shared(p, "en");
    }

    /// <summary>The packs <see cref="Tables"/> reads, for the tests that read a raw table row beside the tables.</summary>
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    /// <summary><see cref="Tables"/> for the tests that read the KR description tables (string/kr/*): they skip on data
    /// without them (the GMS2 data, also when it runs as the "kms" set).</summary>
    static GameTables KrTables()
    {
        var t = Tables();
        Assume.That(UiDataRows.IsKr(packs), "needs the KMS data: string/kr description tables");
        return t;
    }

    static bool gms2 { get => gms2BySet.Value; set => gms2BySet.Value = value; }
    static readonly PerDataSet<bool> gms2BySet = new();

    const uint ArrowStream = 10500001, ArrowBarrage = 10500021, ArrowBarrageNeeds = 10500011;

    /// <summary>The 10500011 level Arrow Barrage needs: 1 in the KMS job row; 3 in the GMS2 skill file's levels, whose
    /// CharacterBalance_01 levels (the KMS row's) are off in that data.</summary>
    static ushort BarrageNeedsLevel => gms2 ? (ushort)3 : (ushort)1;

    [Test]
    [GameData]
    public void TheArcherJobRowsAndSkillData()
    {
        var t = Tables().Skills;
        var job = t.Jobs.GetJobData(50);
        Assert.That(job, Is.Not.Null);
        Assert.That((job.SubJob1, job.SubJob2, job.GetSubJob(1), job.GetSubJob(2)), Is.EqualTo((500, 501, 500, 501)));
        var row = job.FindSkill(ArrowStream);
        Assert.That((row.UiX, row.UiY, row.JobLevel, row.IsLearn, row.QuickSlotPriority), Is.EqualTo((0, 0, 1, true, 1)));
        Assert.That((row.GetRequireLevel(1), row.GetRequireLevel(2), row.GetRequireLevel(12), row.GetRequireLevel(20)), Is.EqualTo(((ushort)0, (ushort)10, (ushort)30, (ushort)30)));
        var barrage = job.FindSkill(ArrowBarrage);
        Assert.That(barrage.RequireSkillIds, Is.EqualTo(new uint[] { 10500001, 10500011 }));
        Assert.That(barrage.RequireSkillLevels, Is.EqualTo(new ushort[] { 3, BarrageNeedsLevel }));
        // a sub skill finds the row of its skill
        Assert.That(job.GetSkillData(10500152)?.SkillId, Is.EqualTo(10500151u));
        Assert.That(job.FindSkill(10500261).RequireQuestId, Is.EqualTo(40002795u));

        var s = t.GetSkillData(ArrowStream);
        Assert.That(s, Is.Not.Null);
        Assert.That((s.MainType, s.AttackType, s.RangeType, s.Icon), Is.EqualTo((2, 1, 2, "./Data/Resource/Image/skill/icon/10500001.png")));
        Assert.That(s.Weapons, Does.Contain(new SkillWeapon(0, 51)));
        Assert.That(s.MaxLevelRaw, Is.GreaterThanOrEqualTo((ushort)10));
        // the job's maxLevel caps the window's level ("1/10" in the capture)
        Assert.That(t.MaxLevel(s), Is.EqualTo((ushort)10));
        Assert.That(JobTable.GetJobRank(500), Is.EqualTo(1));
        Assert.That(JobTable.GetJobRank(501), Is.EqualTo(2));
        Assert.That((Tables().SkillPointLimitLevel1, Tables().SkillPointLimitLevel2), Is.EqualTo((80, 80)));      // constants.xml: 80, and 80 under JobChange_02
    }

    [Test]
    [GameData]
    public void ALevelOneArcherHasNoPointsAndOnlyTheFreeSkills()
    {
        var t = Tables().Skills;
        var js = new JobSystem(t);
        // the skills of a new archer's book (as the server sends it): learnt-with-rank skills learnt, the others not
        var book = t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)).ToList();
        js.Read(1, 50, book);
        Assert.That(js.SubJob, Is.EqualTo(500));
        Assert.That(js.FindSkill(ArrowStream).Learned, Is.True);
        Assert.That(js.GetUsedPoint(1), Is.EqualTo(0));

        var sim = new SkillPointSimulator(t, js, _ => false);
        sim.Reset(1, js.SubJob, js.GetSkills(false, true), new Dictionary<int, int>(), 0);
        Assert.That((sim.JobRank, sim.GetTotalPoints(1), sim.GetRemainPoints(1), sim.GetTotalPoints(2)), Is.EqualTo((1, 0, 0, 0)));
        Assert.That(sim.CanLevelUp(ArrowStream), Is.False);         // no points
        Assert.That(sim.CanLevelDown(ArrowStream), Is.False);       // learnt with the rank at level 1
        Assert.That(sim.CheckRequirements(10500041, 1), Is.False);  // needs level 10
        Assert.That(sim.CheckRequirements(ArrowStream, 1), Is.True);
        Assert.That(sim.IsChanged(), Is.False);

        // level 20: 11 rank 1 points; Arrow Stream to 2 needs level 10
        sim.Reset(20, js.SubJob, js.GetSkills(false, true), new Dictionary<int, int> { [1] = 2 }, 1);
        Assert.That((sim.GetTotalPoints(1), sim.GetRemainPoints(1), sim.GetTotalPoints(2)), Is.EqualTo((11 + 2 + 1, 14, 0 + 0 + 1)));
        Assert.That(sim.LevelUp(ArrowStream), Is.True);
        Assert.That((sim.GetEditSkill(ArrowStream).Level, sim.GetRemainPoints(1), sim.IsChanged()), Is.EqualTo(((ushort)2, 13, true)));
        Assert.That(sim.GetChanged(0).Select(s => s.Id), Is.EqualTo(new[] { ArrowStream }));
        Assert.That(sim.GetUsedPoints(0), Is.EqualTo(new[] { (ArrowStream, 1) }));
        Assert.That(sim.LevelDown(ArrowStream, out _), Is.True);
        Assert.That(sim.IsChanged(), Is.False);
        // Arrow Barrage needs Arrow Stream 3 and 10500011 at BarrageNeedsLevel (and level 16)
        Assert.That(sim.CanLevelUp(ArrowBarrage), Is.False);
        sim.LevelUp(ArrowStream); sim.LevelUp(ArrowStream);
        while (sim.GetEditSkill(ArrowBarrageNeeds).Level < BarrageNeedsLevel) Assert.That(sim.LevelUp(ArrowBarrageNeeds), Is.True);
        Assert.That(sim.CanLevelUp(ArrowBarrage), Is.True);
        Assert.That(sim.LevelUp(ArrowBarrage), Is.True);
        Assert.That(sim.GetEditSkill(ArrowBarrage).Learned, Is.True);
        // taking Arrow Stream back below 3 breaks Barrage's requirement and is undone
        Assert.That(sim.LevelDown(ArrowStream, out var bad), Is.False);
        Assert.That((bad, sim.GetEditSkill(ArrowStream).Level), Is.EqualTo((ArrowBarrage, (ushort)3)));
        sim.Commit(0);
        Assert.That(sim.IsChanged(), Is.False);
        sim.ResetRank(1);
        Assert.That((sim.GetEditSkill(ArrowStream).Level, sim.GetEditSkill(ArrowStream).Learned, sim.GetEditSkill(ArrowBarrage).Learned), Is.EqualTo(((ushort)1, true, false)));
    }

    [Test]
    [GameData("kms", "gms2")]
    public void TheSkillTooltipOfALevelOneArrowStream()
    {
        var tables = Tables();
        var t = tables.Skills;
        var js = new JobSystem(t);
        js.Read(1, 50, t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)));
        var player = new SkillTooltipPlayer { Jobs = js, Level = 1 };
        var o = SkillTooltip.Build(tables, player, ArrowStream, 1, 0x10, true);
        Assert.That(o, Is.Not.Null);
        Assert.That((o["tooltip"], o["skillName"], o["iconPath"], o["tooltipAlign"]),
            Is.EqualTo(("export_common_tooltip_kindsSkill", "Arrow Stream", "./Data/Resource/Image/skill/icon/10500001.png", 5)));
        var stat = (Dictionary<string, object>)o["statDescription"];
        Assert.That((stat["type"], stat["level"]), Is.EqualTo((1, "Level 1")));
        // learnt, on no quick slot: the right-click hint
        Assert.That(o.ContainsKey("enablePuton") && !o.ContainsKey("itemEquip"), Is.True);
        // the capture: "[Requirements]" alone (the job row has a level list, level 1 needs none)
        var req = ((List<object>)o["requireDescription"]).Cast<Dictionary<string, object>>().ToList();
        Assert.That(req.Select(r => r["text"]), Is.EqualTo(new[] { "[Requirements]" }));
        // Active; Long Range / Physical; Weapon Required: Two-handed Bow, gray with no weapon: the entry is rh 51 lh 0 and
        // FUN_1409e6d00 matches an empty left hand to lh 0
        var extra = ((List<object>)o["extraDescription"]).Cast<Dictionary<string, object>>().ToList();
        Assert.That(extra.Select(r => ((string)r["text"], (string)r["color"])), Is.EqualTo(new[]
            { ("Active", "aaaaaa"), ("Long Range / Physical", "aaaaaa"), ("Weapon Required: Two-handed Bow", "aaaaaa") }));
        Assert.That(SkillTooltip.Weapons(tables, 51, 0, t.GetSkillData(ArrowStream).Weapons).Allowed, Is.True);
        // other weapons in both hands: red
        player.EquipSubtype = slot => slot == 5 ? 52 : slot == 4 ? 53 : 0;
        var held = ((List<object>)SkillTooltip.Build(tables, player, ArrowStream, 1, 0x10, true)["extraDescription"]).Cast<Dictionary<string, object>>().Last();
        Assert.That(held["color"], Is.EqualTo("ff4040"));
        player.EquipSubtype = _ => 0;
        // the description's {0} fields are filled from the level's stringParam
        var desc = (string)o["skillDescription"];
        Assert.That(desc, Is.Not.Empty);
        Assert.That(desc, Does.Not.Contain("{0}"));
        // on a quick slot: "Equipped" instead of the hint
        player.QuickSlotOf = _ => 3;
        var q = SkillTooltip.Build(tables, player, ArrowStream, 1, 0x10, true);
        Assert.That((q["itemEquip"], q.ContainsKey("enablePuton")), Is.EqualTo(("Equipped", false)));
        // 10500021 at level 1: level 16 and Arrow Stream 3 unmet (red); 10500011 at 1 learnt with the rank, yellow where 1 is
        // enough (KMS) and red where it needs 3 (GMS2)
        var b = ((List<object>)SkillTooltip.Build(tables, player, ArrowBarrage, 1, 0x10, false)["requireDescription"]).Cast<Dictionary<string, object>>().ToList();
        TestContext.WriteLine(string.Join(" | ", b.Select(r => $"{r["text"]} {r["color"]}")));
        Assert.That(b.Count, Is.EqualTo(4));
        Assert.That(b.Skip(1).Select(r => (string)r["color"]), Is.EqualTo(new[] { "ff4040", "ff4040", BarrageNeedsLevel <= 1 ? "ffd400" : "ff4040" }));
        Assert.That((string)b[1]["text"], Is.EqualTo("Level 16+"));
        Assert.That((string)b[2]["text"], Is.EqualTo("Arrow Stream [Level 3+]"));
    }

    /// <summary>The KMS description rows carry {n} fields the client fills from the level's stringParam. A row of the restore data
    /// whose English text lost them (the pack's per-level English text copied instead) showed one level's numbers at every level.
    /// Raging Slash: 62, 65, 68, 71, 74, 77 ... percent from level 1 on.</summary>
    [Test]
    [GameData("kms")]
    public void TheSkillDescriptionFillsTheNumbersOfTheLevel()
    {
        var t = KrTables();
        foreach (var (level, percent) in new[] { (1, 62), (2, 65), (4, 71), (6, 77), (12, 95) })
        {
            var text = SkillTooltip.Description(t, 10200001, level);
            Assert.That(text, Does.Contain(percent + "%"), $"level {level}");
            Assert.That(text, Does.Not.Contain("{"), $"level {level}");
        }
    }

    /// <summary>Every description row of a skill whose first two levels give different stringParam values has a {n} field to take them,
    /// and the text filled for those two levels shows no field left over.</summary>
    [Test]
    [GameData("kms")]
    public void EveryDescriptionWithLevelNumbersHasItsFields()
    {
        var t = KrTables();
        var rows = GameStrings.Parse(packs.Read("Xml", "string/kr/stringskilldescription.xml")).Root.Descendants("key");
        var field = new System.Text.RegularExpressions.Regex(@"\{\d+\}");
        var bad = new List<string>(); var left = new List<string>(); int checkedRows = 0;
        foreach (var row in rows)
        {
            if (!uint.TryParse((string)row.Attribute("id"), out var id)) continue;
            if (string.IsNullOrEmpty((string)row.Attribute("name"))) continue;
            var l1 = t.Skills.Skills.GetSkillLevelData(id, 1)?.StringParam;
            var l2 = t.Skills.Skills.GetSkillLevelData(id, 2)?.StringParam;
            if (string.IsNullOrEmpty(l1) || string.IsNullOrEmpty(l2) || l1 == l2) continue;
            checkedRows++;
            if (!field.IsMatch((string)row.Attribute("name") ?? "")) bad.Add(id.ToString());
            foreach (var level in new[] { 1, 2 })
                if (field.IsMatch(SkillTooltip.Description(t, id, level))) left.Add(id + "/" + level);
        }
        TestContext.WriteLine($"rows with level numbers: {checkedRows}, without fields: {bad.Count}, fields left after filling: {left.Count}");
        Assert.That(checkedRows, Is.GreaterThan(300));
        Assert.That(bad, Is.Empty, "skill ids whose description has no {n} field: " + string.Join(", ", bad.Take(40)));
        Assert.That(left, Is.Empty, "skill id/level rows with a field left after filling: " + string.Join(", ", left.Take(40)));
    }

    /// <summary>The KMS rows that spell their numbers out in the text although the level has a stringParam.</summary>
    static readonly HashSet<uint> HardCodedNumbers = new() { 10600212, 10800261 };

    /// <summary>The same for an additional effect's tooltip text (stringAdditionalDescription.xml): a row whose level has a stringParam
    /// has {n} fields to take it, and the text filled for the level shows no field left over.</summary>
    [Test]
    [GameData("kms")]
    public void EveryAdditionalDescriptionWithLevelNumbersHasItsFields()
    {
        var t = KrTables();
        var rows = GameStrings.Parse(packs.Read("Xml", "string/kr/stringadditionaldescription.xml")).Root.Descendants("key");
        var field = new System.Text.RegularExpressions.Regex(@"\{\d+\}");
        var bad = new List<string>(); var left = new List<string>(); int checkedRows = 0;
        foreach (var row in rows)
        {
            if (!uint.TryParse((string)row.Attribute("id"), out var id) || !ushort.TryParse((string)row.Attribute("level"), out var level)) continue;
            var cur = t.Additional.GetLevel(id, level)?.StringParam;
            if (string.IsNullOrEmpty(cur)) continue;
            if (string.IsNullOrEmpty((string)row.Attribute("tooltipDescription"))) continue;
            checkedRows++;
            if (HardCodedNumbers.Contains(id)) continue;
            if (!field.IsMatch((string)row.Attribute("tooltipDescription") ?? "")) bad.Add(id + "/" + level);
            if (field.IsMatch(t.AdditionalDescription(id, level, "tooltipDescription"))) left.Add(id + "/" + level);
        }
        TestContext.WriteLine($"additional rows with level numbers: {checkedRows}, without fields: {bad.Count}, fields left after filling: {left.Count}");
        Assert.That(checkedRows, Is.GreaterThan(500));
        Assert.That(bad, Is.Empty, "additional id/level rows whose tooltip has no {n} field: " + string.Join(", ", bad.Take(40)));
        Assert.That(left, Is.Empty, "additional id/level rows with a field left after filling: " + string.Join(", ", left.Take(40)));
    }

    [Test]
    public void LevelSkillPointsFollowTheLimits()
    {
        Assert.That(JobSystem.GetLevelSkillPoint(9, 1, 80, 100), Is.EqualTo(0));
        Assert.That(JobSystem.GetLevelSkillPoint(10, 1, 80, 100), Is.EqualTo(1));
        Assert.That(JobSystem.GetLevelSkillPoint(90, 1, 80, 100), Is.EqualTo(71));
        Assert.That(JobSystem.GetLevelSkillPoint(59, 2, 80, 100), Is.EqualTo(0));
        Assert.That(JobSystem.GetLevelSkillPoint(60, 2, 80, 100), Is.EqualTo(1));
        Assert.That(JobSystem.GetLevelSkillPoint(120, 2, 80, 100), Is.EqualTo(41));
        Assert.That(JobSystem.GetLevelSkillPoint(50, 3, 80, 100), Is.EqualTo(0));
    }

    [Test]
    public void SkillPointAndSkillBookTreePacketsRoundTrip()
    {
        var b = SkillPointPacket.Write(7, new (int, IEnumerable<(int, int)>)[] { (1, new[] { (1, 3), (2, 1) }), (2, new[] { (1, 2) }) }, 4);
        var p = SkillPointPacket.Read(new ByteReader(b));
        var pts = new SkillPoints();
        pts.Apply(p);
        Assert.That((p.First, pts.RankTotal(1), pts.RankTotal(2), pts.Source(2, 1), pts.Source(1, 2), pts.Extra), Is.EqualTo((7, 5, 1, 2, 1, 4)));

        var t = SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(3, 42, new[] { new SkillTreeTab(42, "abcdefghijkl", new[] { (10500001, 2) }) })));
        Assert.That((t.Mode, t.MaxTabs, t.TabId, t.Tabs.Count, t.Tabs[0].Name, t.Tabs[0].Slots[0]), Is.EqualTo((0, 3, 42L, 1, "abcdefghij", (10500001, 2))));
    }
}
