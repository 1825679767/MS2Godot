using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The global client shows a skill book beside the skill it teaches (ASTooltip::FUN_1409e1ff0, @gms 0x140547db0).</summary>
[DataFixture]
public class Gms2SkillBookTooltipTests
{
    /// <summary>The first book of the global data and the skill it teaches.</summary>
    internal const int Book = 40000002;

    /// <summary>The two sides of a skill book's tooltip: the item, and the skill at level 1 for a player who has not learned it.</summary>
    internal static void IsBook(IDictionary<string, object> tip, UiModel model, int id, string caption = null)
    {
        Assert.That(tip?["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompareSkill"));
        var lhs = (IDictionary<string, object>)tip["lhsTooltip"];
        var rhs = (IDictionary<string, object>)tip["rhsTooltip"];
        Assert.That(lhs["itemName"], Is.EqualTo(model.Tables.ItemName(id)));
        var skill = SkillTooltip.Build(model.Tables, model.SkillTooltipPlayer(), (uint)model.Tables.Items.Get(id).SkillId, 1, 0x80, false);
        Assert.That((rhs["tooltip"], rhs["iconPath"]), Is.EqualTo(("export_common_tooltip_kindsSkill", skill["iconPath"])));
        object Puton(IDictionary<string, object> side) => side.TryGetValue("enablePuton", out var v) ? v : null;
        if (caption != null) Assert.That((Puton(lhs), Puton(rhs)), Is.EqualTo((caption, "")));
    }

    internal static void SetPlayer(UiModel model) =>
        model.SkillTooltipPlayer = () => new SkillTooltipPlayer { Jobs = new JobSystem(model.Tables.Skills), Level = 60 };

    /// <summary>Every item of the data: exactly the global data's 28 skill books have the skill's side, each with both sides
    /// filled; the right click's line is on the item's side only.</summary>
    [Test, GameData]
    public void EverySkillBookShowsTheSkillItTeaches()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        SetPlayer(model);
        int books = 0;
        Assert.Multiple(() =>
        {
            foreach (int id in ItemFunctionSweepTests.ItemIds(packs).Distinct())
            {
                if (model.Tables.Items.Get(id) is not { Type: 2 } d) continue;
                var tip = new ItemTooltip(model, 0x80);
                bool book = tip.FillSkillBook(Item.Create(d, 1), "buy");
                if (!book) { if (tip.Data.Count != 0) Assert.Fail($"{id}: filled"); continue; }
                books++;
                IsBook(tip.Data, model, id, "buy");
            }
        });
        Assert.That(books, Is.EqualTo(DataSets.Name == "gms2" ? 28 : 0));
    }

    /// <summary>Without a player to read there is only the item's side; a shop's list goes through the same tooltip, with the
    /// buy line on the item (unit_141347b10.cpp:401).</summary>
    [Test, GameData("gms2")]
    public void AShopsSkillBookHasTheBuyLineOnTheItem()
    {
        var model = new UiModel(GameTables.Shared(TestData.Packs(DataSets.Dir()), "en")) { HasLocalPlayer = true };
        var item = Item.Create(model.Tables.Items, Book, 1);
        var alone = new ItemTooltip(model, 0x80);
        Assert.That(alone.FillSkillBook(item), Is.True);
        Assert.That((alone.Data.ContainsKey("lhsTooltip"), alone.Data.ContainsKey("rhsTooltip")), Is.EqualTo((true, false)));
        SetPlayer(model);
        IsBook(MeratProductTooltip.Compared(model, item, k => k, 0x80, true), model, Book, model.Tables.Common(0x758));
    }
}
