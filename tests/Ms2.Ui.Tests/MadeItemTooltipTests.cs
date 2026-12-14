using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using static Ms2.Ui.Tests.DungeonRoomPanelTests;

namespace Ms2.Ui.Tests;

/// <summary>The tooltip of an item the dungeon rooms preview, made from its data alone (needs MS2_DATA).</summary>
[DataFixture]
public class MadeItemTooltipTests
{
    /// <summary>
    /// A made CItem has its constant option (FUN_14052b130 -> CItemStatus::GenerateOptions -> CItemOptionTable::CreateOption), so the
    /// tooltip's main stat row shows the weapon's base attack, not 0. Every previewed weapon whose constant option has an attack: the row's
    /// minimum is not "0" (and holds the value where it is under a thousand).
    /// </summary>
    [Test]
    [GameData]
    public void AMadeWeaponsTooltipShowsItsConstantAttack()
    {
        var t = Tables();
        var model = new UiModel(t);
        var seen = new HashSet<int>();
        int weapons = 0;
        foreach (var room in t.DungeonRooms.RoomList)
            foreach (bool boxes in new[] { false, true })
                foreach (var entry in DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60, null, boxes))
                {
                    if (!seen.Add(entry.ItemId)) continue;
                    var item = Item.Create(t.Items, entry.ItemId, entry.Rank);
                    var d = item?.Data;
                    if (d == null || d.Type != 1 || !(d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38) || d.ConstantId == 0) continue;
                    if (t.ItemOptions.ConstantOptions(d, item.Rarity) is not { } c || !c.Stat.TryGetValue(0x1b, out int min) || min == 0) continue;
                    var tip = new ItemTooltip(model, 0x200);
                    Assert.That(tip.Fill(item), Is.True);
                    var row = (Dictionary<string, object>) tip.Data["statDescription"];
                    weapons++;
                    Assert.That((string) row["min"], Is.Not.EqualTo("0"), "item " + entry.ItemId + " min attack " + min);
                    if (min < 1000) Assert.That((string) row["min"], Does.Contain(min.ToString()), "item " + entry.ItemId);
                }
        TestContext.Out.WriteLine($"previewed weapons with a constant attack: {weapons}");
        if (weapons == 0) Assert.Ignore("this data previews no weapon with a constant attack");
    }

    /// <summary>
    /// createType 3 constant option values (ItemOptionConstant::LoadLuaValues @0x1405d3490, ItemOptionValueRef::FUN_1405ce670
    /// @0x1405ce670, itemoptiondata_2.cpp:339-1366): Featherlight Runic Blade (15400068, rank 4, subtype 0x36, optionLevel 30,
    /// recommendJobs 90, constantID 154010201) computes wapmin=285, wapmax=488, hp=38, map=6 from the client formulas, and
    /// its tooltip displays 285 and 488 instead of 0. Companion GMS2 test: <see cref="Gms2FeatherlightRunicBladeConstantOptionsLoad"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void CreateType3FeatherlightRunicBladeMatchesClientFormula()
    {
        var t = Tables();
        var model = new UiModel(t);
        var item = Item.Create(t.Items, 15400068, 4);
        Assert.That(item, Is.Not.Null);
        var c = t.ItemOptions.ConstantOptions(item.Data, 4);
        Assert.That(c.HasValue, Is.True);
        Assert.That(c.Value.Stat, Is.EqualTo(new Dictionary<int, int>
        {
            [0x1b] = 285,
            [0x1c] = 488,
            [4] = 38,
            [0x18] = 6,
        }));
        var tip = new ItemTooltip(model, 0x200);
        Assert.That(tip.Fill(item), Is.True);
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        Assert.That((string)row["min"], Is.EqualTo("285"));
        Assert.That((string)row["max"], Is.EqualTo("488"));
    }

    /// <summary>Companion GMS2 test for <see cref="CreateType3FeatherlightRunicBladeMatchesClientFormula"/>.</summary>
    [Test]
    [GameData("gms2")]
    public void Gms2FeatherlightRunicBladeConstantOptionsLoad()
    {
        var t = Tables();
        var model = new UiModel(t);
        var item = Item.Create(t.Items, 15400068, 4);
        if (item == null) Assert.Ignore("this data has no item 15400068");
        var c = t.ItemOptions.ConstantOptions(item.Data, 4);
        Assert.That(c.HasValue, Is.True);
        Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0));
        var tip = new ItemTooltip(model, 0x200);
        Assert.That(tip.Fill(item), Is.True);
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        Assert.That((string)row["min"], Is.Not.EqualTo("0"));
    }

    /// <summary>
    /// Whole-list check for createType 3 constant options (itemoptiondata_2.cpp:339-1366): every previewed dungeon weapon
    /// with a constantID resolves non-null constant options with a non-zero min and max attack (including every shared
    /// createType 3 constant code). Companion GMS2 test: <see cref="AMadeWeaponsTooltipShowsItsConstantAttack"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void EveryPreviewedWeaponResolvesCreateType3ConstantAttack()
    {
        var t = Tables();
        var seen = new HashSet<int>();
        int checkedCount = 0;
        foreach (var room in t.DungeonRooms.RoomList)
            foreach (bool boxes in new[] { false, true })
                foreach (var entry in DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60, null, boxes))
                {
                    if (!seen.Add(entry.ItemId)) continue;
                    var item = Item.Create(t.Items, entry.ItemId, entry.Rank);
                    var d = item?.Data;
                    if (d == null || d.Type != 1 || !(d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38) || d.ConstantId == 0) continue;
                    var c = t.ItemOptions.ConstantOptions(d, item.Rarity);
                    Assert.That(c.HasValue, Is.True, $"item {entry.ItemId} rank {item.Rarity} constantID {d.ConstantId}");
                    Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0), $"item {entry.ItemId} min attack");
                    Assert.That(c.Value.Stat.GetValueOrDefault(0x1c), Is.GreaterThan(0), $"item {entry.ItemId} max attack");
                    checkedCount++;
                }
        TestContext.Out.WriteLine($"previewed weapons checked (including createType 3): {checkedCount}");
        Assert.That(checkedCount, Is.GreaterThanOrEqualTo(60));
    }

    /// <summary>
    /// Whole-list sweep over every KMS item whose constantID has a createType 3 rank in table/itemoptionconstant.xml:
    /// ConstantOptions returns a non-null table (never null as before LoadLuaValues was ported) and every weapon in that
    /// set resolves positive min and max attack. Companion GMS2 test: <see cref="Gms2FeatherlightRunicBladeConstantOptionsLoad"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void EveryCreateType3ConstantItemResolvesWithoutNull()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var root = GameStrings.Parse(packs.Read("Xml", "table/itemoptionconstant.xml")).Root;
        var ct3Codes = new HashSet<int>();
        foreach (var opt in root.Elements("option"))
            foreach (var r in opt.Elements("rank"))
                if ((string)r.Attribute("createType") == "3")
                    ct3Codes.Add(ItemData.Atoi((string)opt.Attribute("code") ?? "0"));
        var t = Tables();
        int items = 0, weapons = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs).Distinct())
        {
            var d = t.Items.Get(id);
            if (d == null || d.ConstantId == 0 || !ct3Codes.Contains(d.ConstantId)) continue;
            int rank = d.Rank != 0 ? d.Rank : 1;
            var c = t.ItemOptions.ConstantOptions(d, rank);
            Assert.That(c.HasValue, Is.True, $"item {id} rank {rank} constantID {d.ConstantId}");
            items++;
            if (d.Type == 1 && d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38)
            {
                Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0), $"weapon {id} wapmin");
                Assert.That(c.Value.Stat.GetValueOrDefault(0x1c), Is.GreaterThan(0), $"weapon {id} wapmax");
                weapons++;
            }
        }
        TestContext.Out.WriteLine($"createType 3 codes: {ct3Codes.Count}, items: {items}, weapons: {weapons}");
        Assert.That(items, Is.GreaterThanOrEqualTo(350));
    }
}
