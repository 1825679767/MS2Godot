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
}
