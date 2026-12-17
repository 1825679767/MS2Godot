using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class ItemSocketTableTests
{
    static ItemData Accessory(int subtype, int level, int skinType = 0) =>
        new() { Type = 1, Subtype = subtype, LevelLimit = level, SkinType = skinType };

    [Test]
    public void AnItemWithoutASocketDataIdTakesTheLuaMaxCount()
    {
        // CItemSocketTable::GetMaxSocketCount (itemsocketsystemutil.cpp:1462) asks calcItemSocketMaxCount for an item
        // without a socketDataId: a level 50 earring, necklace or ring has one socket at grade 3 and three above it
        var t = ItemSocketTable.Empty;
        Assert.Multiple(() =>
        {
            Assert.That(t.GetMaxSocketCount(Accessory(12, 50), 3, _ => true), Is.EqualTo(1));
            Assert.That(t.GetMaxSocketCount(Accessory(19, 60), 4, _ => true), Is.EqualTo(3));
            Assert.That(t.GetMaxSocketCount(Accessory(20, 70), 6, _ => true), Is.EqualTo(3));
            Assert.That(t.GetMaxSocketCount(Accessory(20, 70), 2, _ => true), Is.Zero);
            Assert.That(t.GetMaxSocketCount(Accessory(12, 49), 4, _ => true), Is.Zero, "below level 50");
            Assert.That(t.GetMaxSocketCount(Accessory(12, 50, skinType: 1), 4, _ => true), Is.Zero, "a skin");
            Assert.That(t.GetMaxSocketCount(Accessory(13, 50), 4, _ => true), Is.Zero, "not an accessory");
            Assert.That(t.GetMaxSocketCount(Accessory(12, 50), 4, _ => false), Is.Zero, "socket feature off");
        });
    }

    [Test]
    public void TheLuaMaxCountReadsTheEquipSubtypeAndTheLevelAsAnUnsignedShort()
    {
        Assert.Multiple(() =>
        {
            // GetEquipSubtype is 0 for a non-equip item, so a type 2 item of subtype 12 gets none
            Assert.That(ItemSocketTable.Empty.GetMaxSocketCount(new ItemData { Type = 2, Subtype = 12, LevelLimit = 50 }, 4, _ => true), Is.Zero);
            // the level limit goes in as an unsigned short (:1457): 0x10032 is 50
            Assert.That(ItemSocketTable.Empty.GetMaxSocketCount(Accessory(19, 0x10032), 3, _ => true), Is.EqualTo(1));
        });
    }
}
