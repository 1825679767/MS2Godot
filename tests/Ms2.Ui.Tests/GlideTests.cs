using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>StateGlide's move (stateglide.cpp:303-392) over hand-made glide rows.</summary>
public class GlideMotionTests
{
    static GlideData Row(string attrs) => GlideData.Load(XElement.Parse("<glide id=\"7\" " + attrs + "/>"));

    [Test]
    public void TheSwayIsTheRowsCosineAndZeroWithoutAmplitudeOrFrequency()
    {
        var g = new GlideMotion();
        g.Start(Row("verticalVibrateAmplitude=\"2\" verticalVibrateFrequency=\"4\""), float.NaN, false, 0, 10000);
        Assert.That(g.Sway(), Is.EqualTo(2f).Within(1e-5f), "cos(0)");
        g.Time = 1;
        Assert.That(g.Sway(), Is.EqualTo(0f).Within(1e-5f), "a quarter of the 4 s period");
        g.Time = 2;
        Assert.That(g.Sway(), Is.EqualTo(-2f).Within(1e-5f));
        g.Start(Row("verticalVibrateAmplitude=\"2\""), float.NaN, false, 0, 10000);
        Assert.That(g.Sway(), Is.EqualTo(0f), "FUN_1417c99f0: no frequency, no sway");
    }

    [Test]
    public void TheHorizontalSpeedAddsTheCappedAccelerationAndStopsAt20()
    {
        var g = new GlideMotion();
        g.Start(Row("horizontalVelocity=\"5\" horizontalAccelerate=\"2\" glideHorizontalAccelerateLimit=\"3\""), float.NaN, false, 0, 10000);
        g.Time = 1;
        Assert.That(g.HorizontalSpeed(), Is.EqualTo(7f));
        g.Time = 10;
        Assert.That(g.HorizontalSpeed(), Is.EqualTo(8f), "the acceleration stops at its limit");
        g.Start(Row("horizontalVelocity=\"15\" horizontalAccelerate=\"2\""), float.NaN, false, 0, 10000);
        g.Time = 10;
        Assert.That(g.HorizontalSpeed(), Is.EqualTo(20f), "no limit: the speed itself stops at 20 m/s");
    }

    [Test]
    public void TheVerticalMoveFallsByTheCappedAccelerationLessGravity()
    {
        var g = new GlideMotion();
        g.Start(Row("verticalVelocity=\"1\" verticalAccelerate=\"-2\" glideVerticalAccelerateLimit=\"-3\" gravity=\"0.5\""), float.NaN, false, 0, 10000);
        g.Time = 1;
        // the limit is a min (fFall > limit ? limit : fFall): a -2 fall under a -3 limit becomes -3
        Assert.That(g.VerticalMove(0, 10000, out bool n), Is.EqualTo(1f - 3f - 0.5f));
        Assert.That(n, Is.False);
        g.Time = 10;
        Assert.That(g.VerticalMove(0, 10000, out _), Is.EqualTo(1f - 20f - 0.5f), "a fall past the limit stays");
        g.Start(Row("verticalVelocity=\"1\" verticalAccelerate=\"2\" glideVerticalAccelerateLimit=\"3\""), float.NaN, false, 0, 10000);
        g.Time = 10;
        Assert.That(g.VerticalMove(0, 10000, out _), Is.EqualTo(4f), "a climb stops at its limit");
    }

    [Test]
    public void TheBoundsTopAndTheHeightLimitStopTheClimbOnceWithANotice()
    {
        var g = new GlideMotion();
        var row = Row("verticalVelocity=\"3\" gravity=\"1\" verticalVibrateAmplitude=\"1\" verticalVibrateFrequency=\"4\" heightLimit=\"500\"");
        g.Start(row, float.NaN, false, 0, 1000);
        Assert.That(g.VerticalMove(699, 1000, out bool n), Is.EqualTo(3f + 1f - 1f));
        Assert.That(n, Is.False, "699 is under the bounds top less 300");
        Assert.That(g.VerticalMove(701, 1000, out n), Is.EqualTo(1f), "over it: the sway alone, no gravity");
        Assert.That(n, Is.True);
        Assert.That(g.VerticalMove(0, 1000, out n), Is.EqualTo(1f), "the error stays for the glide");
        Assert.That(n, Is.False, "the notice shows once");

        g.Start(row, 100, false, 0, 100000);
        Assert.That(g.BelowLimit(600, 100000), Is.True, "500 over the start");
        Assert.That(g.BelowLimit(601, 100000), Is.False, "more than heightLimit over the start");
        g.Start(row, float.NaN, false, 0, 100000);
        Assert.That(g.BelowLimit(5000, 100000), Is.True, "no start height known: the height limit is not tested");
    }

    [Test]
    public void AGlideEnteredAgainOverTheLimitDoesNotMoveUpOrDown()
    {
        var g = new GlideMotion();
        var row = Row("verticalVelocity=\"3\" gravity=\"1\"");
        Assert.That(g.Start(row, float.NaN, true, 800, 1000), Is.True, "stateglide.cpp:121-128");
        Assert.That(g.VerticalMove(800, 1000, out bool n), Is.EqualTo(0f));
        Assert.That(n, Is.False);
        Assert.That(g.Start(row, float.NaN, false, 800, 1000), Is.False, "the limit is tested at the enter only from a glide");
    }

    [Test]
    public void AStepMovesTheFramesVelocityInFieldUnits()
    {
        var g = new GlideMotion();
        g.Start(Row("horizontalVelocity=\"4\" verticalVelocity=\"-1\""), float.NaN, false, 0, 10000);
        var move = g.Step(0.5f, new Vector3(1, 0, 0), 0, 10000, out var vel, out _);
        Assert.That(g.Time, Is.EqualTo(0.5f));
        Assert.That(vel, Is.EqualTo(new Vector3(4, 0, 0)));
        Assert.That(move.X, Is.EqualTo(200f).Within(1e-3f), "4 m/s for 0.5 s is 200 units");
        Assert.That(move.Z, Is.EqualTo(-50f).Within(1e-3f));
    }
}

/// <summary>FUN_14176a8c0's glide checks (skillslot.cpp:3156-3189) over a hand-made glide skill, item and row.</summary>
public class GlideCastGateTests
{
    static List<XElement> Levels(XElement e, string name, string attr) => e.Elements(name).ToList();

    const string GlideSkill = "<skill id=\"80010001\"><basic mainType=\"7\"/><level value=\"1\"/></skill>";
    const int GlideItem = 40400001, PlainItem = 20000001, GlideId = 71, GmGlide = 19900011;

    static readonly Dictionary<int, ItemData> items = new()
    {
        [GlideItem] = ItemData.Load(GlideItem, XElement.Parse($"<e><property type=\"5\" param1=\"{GlideId}\"/></e>")),
        [PlainItem] = ItemData.Load(PlainItem, XElement.Parse("<e><property type=\"2\" param1=\"71\"/></e>")),
        [GlideItem + 1] = ItemData.Load(GlideItem + 1, XElement.Parse($"<e><property type=\"5\" param1=\"{GmGlide}\"/></e>")),
    };

    static (SlotWorld, SkillLevelData) World(string onGround = "0")
    {
        var doc = XDocument.Parse("<ms2>" + GlideSkill + "</ms2>");
        var t = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, Levels));
        var glides = GlideDataTable.Load(XDocument.Parse(
            $"<ms2><glide id=\"{GlideId}\" onGroundDisable=\"{onGround}\"/><glide id=\"{GmGlide}\" onGroundDisable=\"{onGround}\"/></ms2>"));
        var w = new SlotWorld
        {
            Tables = t, ItemData = id => items.GetValueOrDefault(id), Jobs = new JobSystem(t), Level = 10,
            Hp = 100, Sp = 100, Ep = 100, Field = new SlotField { CheckFly = true }, Glides = glides,
            Inventory = new[]
            {
                new EquipItem { Id = GlideItem, Uid = 11, Amount = 1 }, new EquipItem { Id = PlainItem, Uid = 12, Amount = 1 },
                new EquipItem { Id = GlideItem + 1, Uid = 13, Amount = 1 },
            },
            TabOf = id => items.ContainsKey(id) ? 2 : -1,
        };
        return (w, CastGate.LevelData(w, 80010001));
    }

    [Test]
    public void TheGlideSkillIsTheGlideStateKind()
    {
        var (_, lv) = World();
        Assert.That(lv, Is.Not.Null);
        Assert.That(lv.Skill.ActionKind, Is.EqualTo(SkillCast.GlideState));
    }

    [Test]
    public void AGlideItemWithARowCastsWhereTheFieldAllowsFlying()
    {
        var (w, lv) = World();
        Assert.That(CastGate.GlideItemId(w, 11), Is.EqualTo(GlideId));
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0));
    }

    [Test]
    public void NoItemNoGlideItemOrNoRowIsRefusedWith0xd()
    {
        var (w, lv) = World();
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0xd), "a quick slot request has no item");
        Assert.That(CastGate.Why(w, lv, true, 12), Is.EqualTo(0xd), "not a glide item (type 2)");
        Assert.That(CastGate.Why(w, lv, true, 99), Is.EqualTo(0xd), "not in the bag");
        w.Glides = GlideDataTable.Empty;
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0xd), "no glide row");
    }

    [Test]
    public void AnOnGroundDisableRowIsRefusedOnOrNearTheGroundWith0xe()
    {
        var (w, lv) = World("1");
        w.Grounded = () => true;
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0xe));
        w.Grounded = () => false;
        w.GroundDistance = () => 99f;
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0xe), "within 100 of the ground");
        w.GroundDistance = () => 100f;
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0));

        var (w2, lv2) = World("0");
        w2.Grounded = () => true;
        Assert.That(CastGate.Why(w2, lv2, true, 11), Is.EqualTo(0), "a row without onGroundDisable starts on the ground");
    }

    [Test]
    public void ANoFlyFieldOrAHouseInBuildModeIsRefusedWith0xfButNotForAGmsGlide()
    {
        var (w, lv) = World();
        w.Field = new SlotField { CheckFly = false };
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0xf));
        w.Field = new SlotField { CheckFly = true, MapType = 3 };
        w.CubeState = s => s == 6;
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0xf), "map type 3 with cube state 6");
        w.CubeState = _ => false;
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0));

        w.Field = new SlotField { CheckFly = false };
        Assert.That(CastGate.Why(w, lv, true, 13), Is.EqualTo(0xf), "the GM row without GM level");
        w.GmLevel = 0x32;
        Assert.That(CastGate.Why(w, lv, true, 13), Is.EqualTo(0), "a GM with the GmGlideSkillID row flies anywhere");
        Assert.That(CastGate.Why(w, lv, true, 11), Is.EqualTo(0xf), "a GM with another row does not");
    }

    static (SlotWorld, SkillLevelData) Gms2World(uint skill = 80010001, string condition = "", string onGround = "0")
    {
        var (w, _) = World("1");
        var row = SkillData.Load(XElement.Parse($"<skill id=\"{skill}\"><basic><kinds type=\"1\" subType=\"6\" state=\"gosGlide\"/></basic>"
            + $"<level value=\"1\"><beginCondition allowBattleRidingState=\"1\">{condition}</beginCondition><glideProperty onGroundDisable=\"{onGround}\"/></level></skill>"), Levels, gms2Row: true);
        w.Glides = GlideDataTable.OfLevels((int)skill, 1, GlideData.LoadGms2((int)skill, null, XElement.Parse($"<glideProperty onGroundDisable=\"{onGround}\"/>")));
        return (w, row.GetLevelData(1));
    }

    /// <summary>The GMS2 CheckConditions (@gms 0x140c42c60) does not read the request's item for a glide, its house test is a
    /// notice the request asks for, and the GM's glide is named by the skill.</summary>
    [Test]
    public void AGms2GlideNeedsNoRequestItemAndAsksTheField()
    {
        var (w, lv) = Gms2World();
        Assert.That(lv.Skill.ActionKind, Is.EqualTo(SkillCast.GlideState));
        w.Grounded = () => true;
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0), "no item, on the ground");

        w.Field = new SlotField { CheckFly = true, MapType = 3 };
        w.CubeState = s => s == 6;
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0), "a house in build mode, silent check");
        Assert.That(CastGate.Why(w, lv, true, 0, showError: true), Is.EqualTo(0xf), "a house in build mode, a cast");

        w.Field = new SlotField { CheckFly = false };
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0xf), "a field without checkFly");
        w.GmLevel = 0x32;
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0xf), "a GM with another glide skill");
        var (gm, gmLv) = Gms2World(CastGate.Gms2GmGlideSkill);
        gm.Field = new SlotField { CheckFly = false };
        Assert.That(CastGate.Why(gm, gmLv, true), Is.EqualTo(0xf), "the GM skill without the level");
        gm.GmLevel = 0x32;
        Assert.That(CastGate.Why(gm, gmLv, true), Is.EqualTo(0));
    }

    /// <summary>The level's own onGroundDisable (skillsystem_gms2.cpp:806-821): refused on the ground or within 100 of it.</summary>
    [Test]
    public void AGms2OnGroundDisableLevelIsRefusedNearTheGround()
    {
        var (w, lv) = Gms2World(onGround: "1");
        w.Grounded = () => true;
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0xe));
        w.Grounded = () => false;
        w.GroundDistance = () => 99f;
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0xe));
        w.GroundDistance = () => 100f;
        Assert.That(CastGate.Why(w, lv, true), Is.EqualTo(0));
    }

    /// <summary>The condition's items (skillsystem_gms2.cpp:822-829): by id, rank and summed count, refused without a notice.</summary>
    [Test]
    public void AGms2SkillNeedsTheItemsItsConditionNamesInTheBag()
    {
        var (w, lv) = Gms2World(condition: $"<item id=\"{GlideItem}\" count=\"2\" rank=\"3\"/>");
        EquipItem Of(int rarity, int amount, int id = GlideItem) => new() { Id = id, Uid = 30 + rarity, Rarity = rarity, Amount = amount };
        int Why(params EquipItem[] bag) { w.Inventory = bag; return CastGate.Why(w, lv, true); }
        Assert.That(Why(), Is.EqualTo(CastGate.NeedItem));
        Assert.That(Why(Of(3, 1)), Is.EqualTo(CastGate.NeedItem), "one of two");
        Assert.That(Why(Of(4, 2)), Is.EqualTo(CastGate.NeedItem), "another rank");
        Assert.That(Why(Of(3, 2, PlainItem)), Is.EqualTo(CastGate.NeedItem), "another item");
        Assert.That(Why(Of(3, 1), Of(3, 1)), Is.EqualTo(0));
        Assert.That(CastNotice.Of(CastGate.NeedItem).Shows, Is.False);
        w.CanUseItem = _ => false;
        Assert.That(Why(Of(3, 2)), Is.EqualTo(CastGate.NeedItem), "not usable");
    }
}

/// <summary>
/// Table/glideData.xml (KMS) and per-skill &lt;glideProperty&gt; rows (GMS2) over the data (needs MS2_DATA / MS2_GMS2_DATA):
/// every glide item (type 5) names an existing glide row, the KMS table keeps the first row of an id, every row moves within
/// the speed cap, and GMS2 glide items pass CastGate with scaled motion rows.
/// </summary>
[DataFixture]
public class GlideDataTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    /// <summary>The ids of every item whose file names type 5, read through <see cref="ItemDataTable"/> (its environment pick).</summary>
    static List<ItemData> GlideItems(PackSet p)
    {
        var table = new ItemDataTable(p);
        var marker = Encoding.UTF8.GetBytes("type=\"5\"");
        var found = new List<ItemData>();
        var itemDataEntries = p.List("Xml").Where(e => e.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e).ToList();
        if (itemDataEntries.Count > 0)
        {
            foreach (var entry in itemDataEntries)
            {
                var bytes = p.Read("Xml", entry);
                if (bytes.AsSpan().IndexOf(marker) < 0) continue;
                var doc = GameStrings.Parse(bytes);
                foreach (var e in doc.Root.Elements("item"))
                    if (int.TryParse((string)e.Attribute("id"), out int id) && table.Get(id) is { Type: 5 } d) found.Add(d);
            }
            return found;
        }
        foreach (var (id, entry) in ItemDataTable.PerItemIndex(p.List("Xml")).OrderBy(kv => kv.Key))
        {
            var bytes = p.Read("Xml", entry);
            if (bytes.AsSpan().IndexOf(marker) < 0) continue;
            if (table.Get(id) is { Type: 5 } d) found.Add(d);
        }
        return found;
    }

    [Test]
    public void TheGms2GlideItemFallsBackToSkillIdWhenParam1IsAbsent()
    {
        var gms = ItemData.Load(40400001, XElement.Parse("<environment><property type=\"5\"/><skill skillID=\"80010001\" skillLevel=\"1\"/></environment>"), false);
        Assert.That(gms.GlideItemId, Is.EqualTo(80010001));
        var kms = ItemData.Load(40400083, XElement.Parse("<environment><property type=\"5\" param1=\"80080001\"/><skill skillID=\"999\"/></environment>"), false);
        Assert.That(kms.GlideItemId, Is.EqualTo(80080001), "param1 wins when present");
    }

    [Test]
    public void ItemSkillIdFallsBackToGlideItemSkillWhenSkillAbsentFromTable()
    {
        var doc = XDocument.Parse("<ms2><skill id=\"80010001\"><basic mainType=\"7\"/><level value=\"1\"/></skill>"
            + "<skill id=\"80010002\"><basic mainType=\"7\"/><level value=\"1\"/></skill></ms2>");
        var t = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList()));
        var w = new SlotWorld { Tables = t };
        var noSkill = ItemData.Load(40400001, XElement.Parse("<environment><property type=\"5\" param1=\"80010001\"/></environment>"), false);
        var kmsUnknown = ItemData.Load(40400083, XElement.Parse("<environment><property type=\"5\" param1=\"80080001\"/><skill skillID=\"80080001\" skillLevel=\"1\"/></environment>"), false);
        var gmsKnown = ItemData.Load(40400002, XElement.Parse("<environment><property type=\"5\"/><skill skillID=\"80010002\" skillLevel=\"1\"/></environment>"), false);

        Assert.That(QuickSlotEdit.ItemSkillId(w, noSkill), Is.EqualTo(w.GlideItemSkill));
        Assert.That(QuickSlotEdit.ItemSkillId(w, kmsUnknown), Is.EqualTo(w.GlideItemSkill), "KMS type-5 item whose SkillId is not in SkillDataTable falls back to GlideItemSkillID");
        Assert.That(QuickSlotEdit.ItemSkillId(w, gmsKnown), Is.EqualTo(80010002), "GMS2 type-5 item whose SkillId is in SkillDataTable resolves to its own skill");
    }

    [Test]
    [GameData]
    public void EveryGlideItemNamesAGlideRow()
    {
        var p = Packs();
        var glides = GlideDataTable.Load(p);
        var raw = p.Exists("Xml", "table/glidedata.xml") ? "table/glidedata.xml" : "table/glideData.xml";
        bool hasTable = p.Exists("Xml", raw);
        var items = GlideItems(p);
        TestContext.Out.WriteLine($"{DataSets.Name}: {glides.Count} glide rows, {items.Count} glide items");
        if (hasTable)
        {
            var ids = GameStrings.Parse(p.Read("Xml", raw)).Root.Elements("glide").Select(g => (int)Xml.UInt(g, "id")).Distinct().Count();
            Assert.That(glides.Count, Is.EqualTo(ids), "one row per id");
        }
        else
        {
            Assert.That(glides.Count, Is.GreaterThan(0), "per-skill glideProperty rows loaded when table/glideData.xml is absent");
        }
        Assert.That(items, Is.Not.Empty);
        var missing = items.Where(i => i.GlideItemId == 0 || glides.Find(i.GlideItemId) == null).Select(i => $"{i.Id}->{i.GlideItemId}").ToList();
        Assert.That(missing, Is.Empty, "glide items without a row");

        var tables = GameTables.Shared(p, "en");
        var w = new SlotWorld { Tables = tables.Skills };
        var badSkills = new List<string>();
        foreach (var item in items)
        {
            int sid = QuickSlotEdit.ItemSkillId(w, item);
            if (hasTable)
            {
                if (sid != w.GlideItemSkill) badSkills.Add($"{item.Id}->{sid}");
            }
            else
            {
                var sk = tables.Skills.GetSkillData((uint)sid);
                if (sk == null || sk.ActionKind != SkillCast.GlideState || sid != item.GlideItemId)
                    badSkills.Add($"{item.Id}->{sid}({sk?.ActionKind.ToString("x") ?? "null"})");
            }
        }
        Assert.That(badSkills, Is.Empty, "type-5 ItemSkillId mismatches");
    }

    [Test]
    [GameData]
    public void EveryGlideRowMovesWithinTheSpeedCap()
    {
        var glides = GlideDataTable.Load(Packs());
        Assert.That(glides.Count, Is.GreaterThan(0), "every data set loads glide rows");
        var bad = new List<string>();
        foreach (var row in glides.Rows)
        {
            var g = new GlideMotion();
            g.Start(row, float.NaN, false, 0, 1e9f);
            Vector3 total = default;
            for (int i = 0; i < 60; i++) total += g.Step(1 / 60f, new Vector3(1, 0, 0), 0, 1e9f, out _, out _);
            if (!float.IsFinite(total.X) || !float.IsFinite(total.Z) || total.X <= 0 || g.HorizontalSpeed() > 20f) bad.Add($"{row.Id}: {total}");
            if (string.IsNullOrEmpty(row.AniIdle) && string.IsNullOrEmpty(row.AniRun)) bad.Add($"{row.Id}: no sequence");
        }
        Assert.That(bad, Is.Empty);
    }

    /// <summary>StateGlide::Set (@gms 0x140c66400) reads the block of the skill level used: every level of every glide skill has its
    /// row, and a skill or level outside the data has none.</summary>
    [Test]
    [GameData("gms2")]
    public void EveryLevelOfEveryGms2GlideSkillHasItsOwnRow()
    {
        var p = Packs();
        var glides = GlideDataTable.Load(p);
        var skills = GameTables.Shared(p, "en").Skills.Skills;
        Assert.That(glides.PerSkill, Is.True);
        var bad = new List<string>();
        var perSkill = new Dictionary<int, int>();
        foreach (var (skill, level, row) in glides.LevelRows)
        {
            perSkill[skill] = perSkill.GetValueOrDefault(skill) + 1;
            if (!ReferenceEquals(glides.Find(0, skill, level), row)) bad.Add($"{skill} {level}: not found");
            var lv = skills.GetSkillLevelData((uint)skill, (ushort)level);
            if (lv == null || lv.Skill.ActionKind != SkillCast.GlideState || !lv.Skill.IsGms2Row) bad.Add($"{skill} {level}: no glide level");
            if (row.HorizontalVelocity <= 0) bad.Add($"{skill} {level}: no speed");
        }
        Assert.That(bad, Is.Empty);
        Assert.That((perSkill.Count, perSkill.Values.Sum()), Is.EqualTo(DataSets.IsLaterGms2Build(p) ? (207, 215) : (168, 176)));
        var free = perSkill.Keys.Where(k => skills.GetSkillLevelData((uint)k, 1).Skill.ConditionAt(1).Items.Count == 0).Order();
        Assert.That(free, Is.EqualTo(new[] { 19900011, 20000021, 20000041, 20000051, 20000071, 20000081, 20000091, 20000101, 20000111,
            20000121, 20000131, 20000141, 20000151, 20000161, 20000171 }), "the glides without an item");
        Assert.That(glides.LevelRows.Where(r => r.Row.OnGroundDisable).Select(r => r.Skill).Distinct().Order(),
            Is.EqualTo(new[] { 80010057, 80080001, 80080002, 80080003, 80080005 }));
        Assert.That(perSkill.Where(e => e.Value > 1).Select(e => e.Key).Order(), Is.EqualTo(new[] { 20000021, 20000141 }));
        Assert.That(glides.Find(0, 20000021, 6), Is.Null, "no such level");
        Assert.That(glides.Find(20000021, 1, 1), Is.Null, "the glide id does not name a row");
    }

    /// <summary>The GMS2 state sets the HP bar from offsetHPBar, the KMS one from nameTagOffset (stateglide.cpp:150-151).</summary>
    [Test]
    [GameData]
    public void TheHpBarOffsetIsTheDataVersionsOwn()
    {
        var glides = GlideDataTable.Load(Packs());
        if (DataSets.HoldsKmsData)
        {
            Assert.That(glides.PerSkill, Is.False);
            Assert.That(glides.Rows.Where(r => r.HpBarOffset != r.NameTagOffset), Is.Empty);
            Assert.That(glides.Rows.Where(r => !ReferenceEquals(glides.Find(r.Id, 1, 1), r)), Is.Empty, "by the glide id, not the skill");
            return;
        }
        var set = glides.LevelRows.Where(r => r.Row.HpBarOffset != 0 || r.Row.NameTagOffset != 0)
            .Select(r => (r.Skill, r.Row.NameTagOffset, r.Row.HpBarOffset)).Order();
        Assert.That(set, Is.EqualTo(new[] { (80010033, -145, -145), (80010051, -190, -190) }));
        var hand = GlideData.LoadGms2(1, XElement.Parse("<kinds offsetNameTag=\"-5\" offsetHPBar=\"-9\"/>"), null);
        Assert.That((hand.NameTagOffset, hand.HpBarOffset, hand.Gravity, hand.HorizontalVelocity), Is.EqualTo((-5, -9, 0f, 0f)), "a level without glideProperty");
    }

    /// <summary>The use check's cost (@gms 0x140c67490): the data gives one glide skill a stamina cost.</summary>
    [Test]
    [GameData("gms2")]
    public void OneGms2GlideSkillCostsStamina()
    {
        var p = Packs();
        var skills = GameTables.Shared(p, "en").Skills.Skills;
        var cost = GlideDataTable.Load(p).LevelRows.Select(r => (r.Skill, skills.GetSkillLevelData((uint)r.Skill, (ushort)r.Level).Ep)).Where(r => r.Ep != 0);
        Assert.That(cost, Is.EqualTo(new[] { (20000171, 20) }));
    }

    [Test]
    [GameData("gms2")]
    public void Gms2GlideItemsResolveRowsWithScaledMotionAndPassCastGate()
    {
        var p = Packs();
        var tables = GameTables.Shared(p, "en");
        var glides = GlideDataTable.Load(p);
        var balloon = tables.Items.Get(40400001);
        var eagle = tables.Items.Get(40400002);
        Assert.That(balloon, Is.Not.Null);
        Assert.That(eagle, Is.Not.Null);
        Assert.That(balloon.GlideItemId, Is.EqualTo(80010001));
        Assert.That(eagle.GlideItemId, Is.EqualTo(80010002));

        var row = glides.Find(80010001);
        Assert.That(row, Is.Not.Null, "balloon glide row loaded from skill/80/80010001.xml");
        Assert.That(row.Gravity, Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(row.HeightLimit, Is.EqualTo(2600f).Within(1e-4f));
        Assert.That(row.HorizontalVelocity, Is.EqualTo(2.5f).Within(1e-4f));
        Assert.That(row.VerticalVelocity, Is.EqualTo(2.5f).Within(1e-4f));
        Assert.That(row.VerticalVibrateAmplitude, Is.EqualTo(3f).Within(1e-4f));
        Assert.That(row.VerticalVibrateFrequency, Is.EqualTo(3f).Within(1e-4f));
        Assert.That(glides.Find(80010033)?.NameTagOffset, Is.EqualTo(-145));

        var w = new SlotWorld
        {
            Tables = tables.Skills,
            ItemData = tables.Items.Get,
            Jobs = new JobSystem(tables.Skills),
            Level = 10,
            Hp = 100,
            Sp = 100,
            Ep = 100,
            Field = new SlotField { CheckFly = true },
            Glides = glides,
            Inventory = new[]
            {
                new EquipItem { Id = 40400001, Uid = 101, Amount = 1, Rarity = 3 },
                new EquipItem { Id = 40400002, Uid = 102, Amount = 1, Rarity = 3 },
            },
            TabOf = _ => 2,
        };
        int balloonSkill = QuickSlotEdit.ItemSkillId(w, balloon);
        int eagleSkill = QuickSlotEdit.ItemSkillId(w, eagle);
        Assert.That(balloonSkill, Is.EqualTo(80010001));
        Assert.That(eagleSkill, Is.EqualTo(80010002));
        Assert.That(CastGate.Why(w, CastGate.LevelData(w, (uint)balloonSkill), true, 101), Is.EqualTo(0));
        Assert.That(CastGate.Why(w, CastGate.LevelData(w, (uint)eagleSkill), true, 102), Is.EqualTo(0));
        // <item id="40400001" count="1" rank="3"/>: the items are counted by their rank (skillsystem_gms2.cpp:826)
        w.Inventory = new[] { new EquipItem { Id = 40400001, Uid = 101, Amount = 1, Rarity = 2 } };
        Assert.That(CastGate.Why(w, CastGate.LevelData(w, (uint)balloonSkill), true, 101), Is.EqualTo(CastGate.NeedItem), "another rank");
    }
}

/// <summary>Per-install cache and session sharing for GMS2 per-skill glide rows.</summary>
[NonParallelizable]
[DataFixture]
public class GlideDataCacheTests
{
    [Test]
    [GameData("gms2")]
    public void Gms2GlideTableUsesInstallCacheWithoutRescanning()
    {
        var packs = new PackSet(DataSets.Dir());
        var dir = Path.Combine(Path.GetTempPath(), "ms2-glidedata-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == packs ? store : null;
            CacheStore.Logged = outcomes.Add;

            var first = GlideDataTable.Load(packs);
            var second = GlideDataTable.Load(packs);

            Assert.That(first.Count, Is.EqualTo(168));
            Assert.That(second.Count, Is.EqualTo(168));
            Assert.That(outcomes.Select(o => (o.Piece, o.Source)).ToArray(),
                Is.EqualTo(new[] { ("glidedata", "parse"), ("glidedata", "cache") }));
            Assert.That(Snapshot.Diff(second, first), Is.Null);
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    [GameData]
    public void BuildCacheAndSharedReuseTheSessionTable()
    {
        var packs = new PackSet(DataSets.Dir());
        bool hasTable = packs.Exists("Xml", "table/glidedata.xml") || packs.Exists("Xml", "table/glideData.xml");
        var dir = Path.Combine(Path.GetTempPath(), "ms2-glidedata-shared-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            CacheStore.Of = p => p == packs ? store : null;
            CacheStore.Logged = outcomes.Add;

            if (hasTable)
            {
                Assert.That(GlideDataTable.BuildCache(packs, store), Is.False, "KMS table/glideData.xml needs no per-install cache");
                var s1 = GlideDataTable.Shared(packs);
                var s2 = GlideDataTable.Shared(packs);
                Assert.That(ReferenceEquals(s1, s2), Is.True);
                Assert.That(outcomes, Is.Empty);
                return;
            }

            Assert.That(GlideDataTable.BuildCache(packs, store), Is.True, "first BuildCache writes the per-install cache");
            Assert.That(GlideDataTable.BuildCache(packs, store), Is.False, "second BuildCache is a no-op");
            var parsed = GlideDataTable.Load(new PackSet(DataSets.Dir()));   // uncached PackSet: fresh parse
            var shared1 = GlideDataTable.Shared(packs);
            var shared2 = GlideDataTable.Shared(packs);
            Assert.That(ReferenceEquals(shared1, shared2), Is.True, "session PackCache reuses one instance");
            Assert.That(outcomes.Select(o => (o.Piece, o.Source)).ToArray(),
                Is.EqualTo(new[] { ("glidedata", "cache") }), "Shared reads the install cache once without rescanning");
            Assert.That(shared1.Count, Is.EqualTo(168));
            Assert.That(Snapshot.Diff(shared1, parsed), Is.Null);
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
