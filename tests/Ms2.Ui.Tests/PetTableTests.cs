using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PT-1: the pet table (CPetData::Load @0x140728320), petExp (CExpTable::LoadPetExp @0x140352e90, GetPetExp @0x140353930),
/// the collection groups (CPetCollectTable, petgroupinfo.cpp) and the pet constants, on both data sets. Each test sweeps every
/// row of the data set's file and compares it with the attributes read straight from the XML.
/// </summary>
[DataFixture]
public class PetTableTests
{
    static IEnumerable<XElement> Rows(PackSet packs, string file, string child, string key)
    {
        var root = GameStrings.Parse(packs.Read("Xml", file)).Root;
        return FeatureElements.Collect(packs, root, child, key).Where(e => FeatureElements.IsAvailable(packs, e));
    }

    static string A(XElement e, string n) => (string)e.Attribute(n);
    static long L(XElement e, string n) => A(e, n) is { } s ? long.Parse(s, CultureInfo.InvariantCulture) : 0;
    static float F(XElement e, string n, float def) => A(e, n) is { } s ? float.Parse(s, CultureInfo.InvariantCulture) : def;

    [Test]
    [GameData]
    public void EveryPetRowIsReadWhole()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = new PetDataTable(packs);
        var rows = Rows(packs, "table/petproperty.xml", "pets", "code").ToList();
        Assert.That(rows, Is.Not.Empty);
        Assert.That(table.Ids.Count(), Is.EqualTo(rows.Select(e => A(e, "code")).Distinct().Count()));
        int slot = 0, group = 0, taming = 0, extract = 0, preview = 0, warp = 0, trace = 0, npcDiffers = 0, skills = 0;
        foreach (var e in rows)
        {
            uint id = (uint)L(e, "code");
            var p = table.Find(id);
            Assert.That(p, Is.Not.Null, $"pet {id}");
            Assert.Multiple(() =>
            {
                Assert.That(p.Id, Is.EqualTo(id), $"{id} code");
                Assert.That(p.Type, Is.EqualTo((int)L(e, "type")), $"{id} type");
                Assert.That(p.SlotNum, Is.EqualTo((uint)L(e, "slotNum")), $"{id} slotNum");
                Assert.That(p.CollectGroupId, Is.EqualTo((uint)L(e, "collectGroupId")), $"{id} collectGroupId");
                Assert.That(p.CollectPreview, Is.EqualTo(A(e, "isCollectPreview") is { } s ? s == "1" : true), $"{id} isCollectPreview");
                Assert.That(p.TamingGroupId, Is.EqualTo((uint)L(e, "tamingGroupID")), $"{id} tamingGroupID");
                Assert.That(p.EnablePetExtraction, Is.EqualTo(A(e, "enablePetExtraction") == "1"), $"{id} enablePetExtraction");
                Assert.That(p.ItemIds, Is.EqualTo((uint)L(e, "itemIDs")), $"{id} itemIDs");
                Assert.That(p.GetItemId(), Is.EqualTo(p.ItemIds == 0 ? id : p.ItemIds), $"{id} GetItemId");
                Assert.That(p.TamingAiPresets, Is.EqualTo((A(e, "tamingAiPresets") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)), $"{id} tamingAiPresets");
                Assert.That(p.PassiveSkill, Is.EqualTo(new PetPassiveSkill((int)L(e, "passiveSkillId"), (ushort)L(e, "passiveSkillLevel"))), $"{id} passive skill");
                Assert.That(p.WarpDistance, Is.EqualTo(F(e, "warpDistance", 1500f)), $"{id} warpDistance");
                Assert.That(p.TraceDistance, Is.EqualTo(F(e, "traceDistance", 300f)), $"{id} traceDistance");
                Assert.That(p.BattleTraceDistance, Is.EqualTo(F(e, "battleTraceDistance", 600f)), $"{id} battleTraceDistance");
                Assert.That(p.NameTagOffsetY, Is.EqualTo(F(e, "nameTagOffsetY", 0f)), $"{id} nameTagOffsetY");
                Assert.That(p.OptionLevel, Is.EqualTo((ushort)L(e, "optionLevel")), $"{id} optionLevel");
                Assert.That(p.ConstantOptionFactor, Is.EqualTo(F(e, "constantOptionFactor", 0f)), $"{id} constantOptionFactor");
                Assert.That(p.NpcId, Is.EqualTo(A(e, "npcID") is { } n ? (uint)long.Parse(n) : id), $"{id} npcID");
                Assert.That(table.NpcIdOf(id), Is.EqualTo(p.NpcId));
                Assert.That(p.Skills.Select(s => (s.SkillId, s.Level)),
                    Is.EqualTo(e.Elements("skill").Select(s => ((int)L(s, "id"), (ushort)L(s, "level")))), $"{id} <skill> rows");
                var ids = (A(e, "additionalEffectID") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                var lv = (A(e, "additionalEffectLevel") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                Assert.That(p.AdditionalEffects.Length, Is.EqualTo(Math.Min(ids.Length, lv.Length)), $"{id} additional effects");
                for (int i = 0; i < p.AdditionalEffects.Length; i++)
                    Assert.That(p.AdditionalEffects[i], Is.EqualTo(new PetAdditionalEffect(uint.Parse(ids[i]), ushort.Parse(lv[i]))), $"{id} effect {i}");
            });
            if (p.SlotNum != 0) slot++;
            if (p.CollectGroupId != 0) group++;
            if (p.TamingGroupId != 0) taming++;
            if (p.EnablePetExtraction) extract++;
            if (!p.CollectPreview) preview++;
            if (p.WarpDistance != 1500f) warp++;
            if (p.TraceDistance != 300f) trace++;
            if (p.NpcId != id) npcDiffers++;
            skills += p.Skills.Length;
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {rows.Count} rows; slotNum {slot}, collectGroup {group}, taming {taming}, extraction {extract}, noPreview {preview}, warp {warp}, trace {trace}, npc!=code {npcDiffers}, skill rows {skills}");
        Assert.That(slot + group + warp + trace, Is.GreaterThan(0), "the sweep sees rows that set non-default values");
        Assert.That(table.Find(0xFFFFFFFEu), Is.Null);
    }

    [Test]
    [GameData]
    public void TheCollectGroupsIndexEveryPet()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = new PetDataTable(packs);
        var groups = Rows(packs, "table/petcollectgroup.xml", "groupInfo", "groupId").Select(e => (int)L(e, "groupId")).ToList();
        var c = table.Collect;
        Assert.That(c.Groups, Is.EquivalentTo(groups));
        foreach (int g in groups) Assert.That(c.Find(g), Is.True, $"group {g}");
        Assert.That(c.Find(-5), Is.False);
        var withGroup = table.Ids.Select(i => table.Find(i)).Where(p => p.CollectGroupId != 0).ToList();
        Assert.That(withGroup, Is.Not.Empty);
        Assert.That(c.PetGroups.Count, Is.EqualTo(withGroup.Count), "Add skips group 0");
        foreach (var p in withGroup)
        {
            Assert.That(c.PetGroups[p.Id], Is.EqualTo((int)p.CollectGroupId));
            Assert.That(c.GroupPets[(int)p.CollectGroupId], Does.Contain(p.Id));
        }
        Assert.That(c.GroupPets.Values.Sum(l => l.Count), Is.EqualTo(withGroup.Count));
        Assert.That(c.GroupPets.ContainsKey(0), Is.False);
    }

    [Test]
    [GameData]
    public void EveryPetExpRowGoesThroughCalcPetExp()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var t = new PetExpTable(packs);
        string[] rowNames = { "normal", "rare", "elite", "excellent", "legendary", "artifact" };
        var rows = Rows(packs, "table/petexp.xml", "exp", "level").ToList();
        Assert.That(rows, Is.Not.Empty);
        int checkedRows = 0;
        foreach (var e in rows)
        {
            int level = (int)L(e, "level");
            for (int r = 0; r < rowNames.Length; r++)
            {
                long exp = L(e, rowNames[r]);
                foreach (ushort arg in new ushort[] { 0, 50, 59, 60, 70, 71 })
                {
                    double f = arg == 60 ? 1.5 : arg == 70 ? 2.25 : 1.0;
                    long want = level > 50 ? long.MaxValue : (long)(exp * f);
                    Assert.That(t.Need((ushort)level, r + 1, arg), Is.EqualTo(want), $"level {level} {rowNames[r]} arg {arg}");
                    checkedRows++;
                }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {rows.Count} exp rows, {checkedRows} values");
        Assert.That(t.Need(1, 7, 0), Is.EqualTo(long.MaxValue), "a row from 7");
        Assert.That(t.Need(51, 1, 0), Is.EqualTo(long.MaxValue), "a level over 50");
        Assert.That(t.Need(0, 1, 0), Is.EqualTo(0), "level 0 is never loaded");
        Assert.That(t.Need(1, 0, 0), Is.EqualTo(0), "row 0 is never loaded");
    }

    /// <summary>calc_petExp run by Lua 5.1 on lua/Precompiled.m2d's chunk: (22000,60) 33000, (55001,60) 82501.5 -> 82501,
    /// (55001,70) 123752.25 -> 123752, (55001,50) and any other arg 55001.</summary>
    [Test]
    public void CalcPetExpKeepsLuasRounding()
    {
        Assert.That(PetExpTable.CalcPetExp(22000, 60), Is.EqualTo(33000));
        Assert.That(PetExpTable.CalcPetExp(55001, 60), Is.EqualTo(82501));
        Assert.That(PetExpTable.CalcPetExp(55001, 70), Is.EqualTo(123752));
        Assert.That(PetExpTable.CalcPetExp(55001, 50), Is.EqualTo(55001));
        Assert.That(PetExpTable.CalcPetExp(55001, 0), Is.EqualTo(55001));
        Assert.That(PetExpTable.CalcPetExp(55001, 71), Is.EqualTo(55001));
    }

    [Test]
    [GameData]
    public void ThePetConstantsComeFromTheConstantsTable()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var k = FeatureElements.Constants(packs);
        Assert.Multiple(() =>
        {
            Assert.That(tables.PetChangeNameMerat, Is.EqualTo((long)k.Float("PetChangeNameMerat", -1)));
            Assert.That(tables.DailyPetEnchantMaxCount, Is.EqualTo(k.Int("DailyPetEnchantMaxCount", -1)));
            Assert.That(tables.TamingPetMaxPoint, Is.EqualTo(k.Int("TamingPetMaxPoint", -1)));
            Assert.That(tables.TamingPetEscapeTime, Is.EqualTo(k.Int("TamingPetEscapeTime", -1)));
            Assert.That(tables.PetNameLengthMin, Is.EqualTo(k.Int("PetNameLengthMin", -1)));
            Assert.That(tables.PetNameLengthMax, Is.EqualTo(k.Int("PetNameLengthMax", -1)));
            Assert.That(tables.PetTrapAreaDistanceEasy, Is.EqualTo(k.Float("PetTrapAreaDistanceEasy", -1)));
            Assert.That(tables.PetTrapAreaDistanceNormal, Is.EqualTo(k.Float("PetTrapAreaDistanceNormal", -1)));
            Assert.That(tables.PetTrapAreaDistanceHard, Is.EqualTo(k.Float("PetTrapAreaDistanceHard", -1)));
            Assert.That(tables.PetTrapAreaEffectEasy, Is.EqualTo(k.String("PetTrapAreaEffectEasy")));
            Assert.That(tables.PetTrapAreaEffectNormal, Is.EqualTo(k.String("PetTrapAreaEffectNormal")));
            Assert.That(tables.PetTrapAreaEffectHard, Is.EqualTo(k.String("PetTrapAreaEffectHard")));
            Assert.That(tables.PetTrapAreaEffectOtherUser, Is.EqualTo(k.String("PetTrapAreaEffectOtherUser")));
            Assert.That(tables.PetTamingMaxPointEffect, Is.EqualTo(k.String("PetTamingMaxPointEffect")));
        });
        // both data sets set these away from the client's built-in defaults (10, 150, 300)
        Assert.That(tables.DailyPetEnchantMaxCount, Is.EqualTo(24));
        Assert.That(tables.TamingPetEscapeTime, Is.EqualTo(300));
        Assert.That(tables.PetTrapAreaDistanceNormal, Is.EqualTo(150f));
        Assert.That(tables.GemPetSkinBaseItemID, Is.EqualTo(70100000u), "not in the tables: the built-in default");
    }
}
