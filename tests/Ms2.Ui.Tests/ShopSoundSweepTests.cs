using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The shop's and the bag's sounds over the whole list, on each data set: every system sound key the shop dialog and the item
/// answers play (UIShopDialog's PlaySystemSound keys, OnItemInventory's s_strWarningBag) and the item design's make sound has a table/systemsound.xml row whose
/// event has a wave in the banks, for each gender; and every Table/uiMaterialSound.xml sound plus the no-material sound
/// (PlayItemSound @0x1414047c0, invenslot.cpp:417, "ms2sound/sound/item") is an event with a wave. A key or a sound without
/// a row or event would play nothing (PlaySystemSound returns 0 when the event cannot be had).
/// </summary>
[DataFixture]
public class ShopSoundSweepTests
{
    static readonly string[] ShopKeys = { "shop_itembuy", ShopController.SellSound, "shop_reset", Ms2.Net.Packets.ItemInventoryAnswer.WarningBagSound,
        Ms2.Ui.Hud.UgcItemEditDialogController.MakeSound };

    static (PackSet, SoundLibrary) Data()
    {
        var d = DataSets.Dir();
        var soundDir = Path.Combine(d, "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {d}");
        var packs = TestData.Packs(d);
        bool kr = TablePath.Region(e => packs.Exists("Xml", e)) == "kr";
        return (packs, new SoundLibrary(soundDir, kr ? 0 : 2));
    }

    [Test]
    [GameData]
    public void EveryShopAndBagSoundKeyAndEveryItemMaterialSoundHasAnEvent()
    {
        var (packs, lib) = Data();
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        var missing = new List<string>();
        int keys = 0, materials = 0;
        foreach (var key in ShopKeys)
            for (int gender = 0; gender < 2; gender++)
            {
                keys++;
                string path = table.Resolve(key, gender, 1);
                if (path == null) missing.Add($"{key}: no row");
                else if (lib.ResolveEvent(path) == null) missing.Add($"{key} ({gender}): {path} has no event");
            }
        var items = GameTables.Shared(packs, "en").Items;
        var sounds = items.UiMaterialRows.Values.Append(items.UiMaterialSound(0)).Distinct().ToList();
        foreach (var s in sounds)
        {
            materials++;
            string path = ItemDataTable.SoundGroup + "/" + s;
            if (lib.ResolveEvent(path) == null) missing.Add($"material {s}: {path} has no event");
        }
        TestContext.Progress.WriteLine($"{DataSets.Dir()}: shop/bag keys x gender {keys}, material sounds {materials}, missing {missing.Count}: {string.Join("; ", missing)}");
        Assert.That(missing, Is.Empty);
    }
}
