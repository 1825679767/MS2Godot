using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>isDisableTooltip of table/setiteminfo.xml: a set with it gives its pieces no set block in the item tooltip
/// (FUN_1409c8020, astooltip.cpp:920, SetItemInfo's flag read as a yes/no text, setiteminfo.cpp:44-46).</summary>
[DataFixture]
public class SetItemTooltipFlagTests
{
    [GameData]
    [Test]
    public void ASetWithItsTooltipTurnedOffHasNoBlockInItsPiecesTooltip()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var root = GameStrings.Parse(packs.Read("Xml", TablePath.Resolve(packs, "setiteminfo.xml") ?? "table/setiteminfo.xml")).Root;
        var off = root.Elements("set").Where(e => ((string)e.Attribute("isDisableTooltip") ?? "").Equals("true", StringComparison.OrdinalIgnoreCase))
            .Select(e => (int)e.Attribute("id")).ToHashSet();
        Assert.That(off, Is.Not.Empty, "the data has sets with the tooltip turned off");
        var read = off.Select(model.Tables.SetItems.Get).Where(s => s != null).ToList();
        Assert.That(read, Is.Not.Empty);
        Assert.That(read.Where(s => !s.DisableTooltip).Select(s => s.Id), Is.Empty, "sets whose flag was not read");

        int shown = 0;
        foreach (int id in read.SelectMany(s => s.ItemIds).Distinct())
        {
            if (Item.Create(model.Tables.Items, id, 3) is not { } item) continue;
            var tip = new ItemTooltip(model, 0x20) { Localize = k => k };
            if (!tip.Fill(item)) continue;
            shown++;
            int blocks = tip.Data.TryGetValue("itemStatusSet", out var v) && v is List<object> l ? l.Count : 0;
            int on = model.Tables.SetItems.SetsOf(item.Data.OriginOrItemId).Count(s => !off.Contains(s.Id));
            Assert.That(blocks, Is.LessThanOrEqualTo(on), $"item {id}: a block of a set whose tooltip is off");
        }
        Assert.That(shown, Is.GreaterThan(0));
    }
}
