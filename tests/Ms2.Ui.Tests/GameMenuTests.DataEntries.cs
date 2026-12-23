using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GitHub issue #252: the entries a data set's table/gamemenu.xml names. An extended server's table has FishingBook in the
/// game group, which no stock client's name table knows: it opens the fishing book. FieldRewards, a window of that server's own client, is
/// no entry here: it is left out and named in <see cref="GameMenuTable.UnknownNames"/>.
/// </summary>
public partial class GameMenuTests
{
    const string ExtendedXml = "<ms2><menuSet type='game'><menu id='ContentsGroup'><child id='IndividualBattle'/></menu><menu id='GameGroup'>" +
        "<child id='FieldRewards'/><child id='LearningQuest'/><child id='LevelUp'/><child id='BlackMarket'/><child id='FishingBook'/><child id='Mastery'/>" +
        "</menu></menuSet></ms2>";

    static GameMenuTable ExtendedTable(string xml) => new(XDocument.Parse(xml), _ => false, _ => true);

    [Test]
    public void TheFishingBookEntryKeepsItsPlace()
    {
        var t = ExtendedTable(ExtendedXml);
        var kids = ChildIds(t, 1003);
        Assert.That(kids, Has.Length.EqualTo(5).And.None.Zero);
        Assert.That(kids[3], Is.EqualTo(GameMenuTable.FishingBookId));
        Assert.That(t.FindIdByUiId(0x4ee6), Is.EqualTo(GameMenuTable.FishingBookId));
    }

    [Test]
    public void AStockTableHasNoFishingBookEntry()
    {
        var t = ExtendedTable(SurvivalXml);
        Assert.That(t.Find(GameMenuTable.FishingBookId), Is.Null);
        Assert.That(t.UnknownNames, Is.Empty);
        Assert.That(t.FindIdByUiId(0x4ee6), Is.Zero);
    }

    [Test]
    public void AnUnknownNameIsLeftOutAndListedOnce()
    {
        Assert.That(ExtendedTable(ExtendedXml).UnknownNames, Is.EqualTo(new[] { "FieldRewards" }));
        var t = ExtendedTable("<ms2><menuSet type='game'><menu id='Nothing'/><menu id='GameGroup'><child id='Nothing'/><child id='Mastery'/></menu></menuSet></ms2>");
        Assert.That(t.UnknownNames, Is.EqualTo(new[] { "Nothing" }));
        Assert.That(t.TopItems().Select(i => i.Id), Is.EqualTo(new[] { 1003 }));
        Assert.That(ChildIds(t, 1003), Has.Length.EqualTo(1));
    }

    [Test]
    public void ATableWithItsOwnSurvivalChildDecidesItself()
    {
        const string gated = "<ms2><menuSet type='game'><menu id='ContentsGroup'><child id='IndividualBattle'/><child id='SurvivalMap' feature='Off'/></menu></menuSet></ms2>";
        var t = new GameMenuTable(XDocument.Parse(gated), f => f == GameMenuTable.SurvivalMenuFeature, e => (string)e.Attribute("feature") != "Off");
        Assert.That(ChildIds(t, 1002), Is.EqualTo(new[] { 19 }), "its child is off by its own feature");
        Assert.That(ChildIds(SurvivalTable(SurvivalXml, GameMenuTable.SurvivalMenuFeature), 1002), Does.Contain(50), "a table that names it in the gamepad set only");
    }

    [Test]
    [GameData]
    public void OnlyFieldRewardsOfTheDatasTableIsNoEntry()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        Assert.That(t.UnknownNames.Where(n => n != "FieldRewards"), Is.Empty);
    }

    /// <summary>Every group of the data's table in the movie: the shown children are the table's, in its order; one that is not shown has a
    /// condition (an event filter, a feature, a check of its own). Each shown one has a caption and a tooltip in the data's strings.</summary>
    [Test]
    [GameData]
    public void EveryGroupShowsTheTablesChildrenInOrder()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;     // the character ability's tooltip needs one
        var (h, c) = Load(model);
        var problems = new List<string>();
        foreach (var top in c.Table.TopItems().Where(i => i.Children.Count > 0))
        {
            string group = c.Table.Find(top.Id).Name;
            var button = h.Invoke(h.Invoke(h.Child("m_menus"), "getChildByName", group), "getChildByName", "m_button");
            var dp = h.Get(button, "dataProvider");
            var rows = Enumerable.Range(0, (int)Rt.ToNumber(h.Get(dp, "length"))).Select(i => h.Invoke(dp, "requestItemAt", i)).ToList();
            var shown = rows.Select(r => Rt.ToString(h.Get(r, "name")).Replace("_event", "")).ToList();
            var defs = top.Children.Select(i => (Item: i, Def: c.Table.Find(i.Id))).ToList();
            var expected = defs.Where(d => d.Def != null && shown.Contains(d.Def.Name)).Select(d => d.Def.Name).ToList();
            TestContext.Out.WriteLine($"{group}: {string.Join(", ", shown)}");
            if (!shown.SequenceEqual(expected) && !shown.SequenceEqual(Enumerable.Reverse(expected))) problems.Add($"{group}: [{string.Join(",", shown)}] for [{string.Join(",", expected)}]");
            foreach (var (item, def) in defs)
            {
                if (def == null || shown.Contains(def.Name)) continue;
                if (item.FilterType.Length == 0 && def.EnabledBy == null) problems.Add($"{group}: {def.Name} is missing");
                else TestContext.Out.WriteLine($"  not shown: {def.Name} ({item.FilterType}{def.EnabledBy})");
            }
            foreach (var (row, name) in rows.Zip(shown))
            {
                string caption = Rt.ToString(h.Get(row, "tooltipName"));
                if (caption.Length == 0 || caption.StartsWith('$')) problems.Add($"{group}: {name} has no caption ({caption})");
                if (c.GetTooltip(new object[] { name }) == null) problems.Add($"{group}: {name} has no tooltip");
            }
        }
        Assert.That(problems, Is.Empty);
    }
}
