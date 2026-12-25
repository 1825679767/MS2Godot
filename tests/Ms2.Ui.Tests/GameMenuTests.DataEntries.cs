using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GitHub issue #252: the entries a data set's table/gamemenu.xml names. An extended server's table has FieldRewards and FishingBook
/// in the game group, which no stock client's name table knows; each name of the data's table must be an entry, in the table's place.
/// </summary>
public partial class GameMenuTests
{
    const string ExtendedXml = "<ms2><menuSet type='game'><menu id='ContentsGroup'><child id='IndividualBattle'/></menu><menu id='GameGroup'>" +
        "<child id='FieldRewards'/><child id='LearningQuest'/><child id='LevelUp'/><child id='BlackMarket'/><child id='FishingBook'/><child id='Mastery'/>" +
        "</menu></menuSet></ms2>";

    static GameMenuTable ExtendedTable(string xml, bool movie = true) => new(XDocument.Parse(xml), _ => false, _ => true, _ => movie);

    [Test]
    public void AnExtendedTablesOwnEntriesKeepTheirPlace()
    {
        var t = ExtendedTable(ExtendedXml);
        var kids = ChildIds(t, 1003);
        Assert.That(kids, Has.Length.EqualTo(6).And.None.Zero);
        Assert.That((kids[0], kids[4]), Is.EqualTo((GameMenuTable.FieldRewardsId, GameMenuTable.FishingBookId)));
        var rewards = t.FindByName("fieldrewards");
        Assert.That((rewards.Id, rewards.Action, rewards.UiId), Is.EqualTo((GameMenuTable.FieldRewardsId, GameMenuActions.ToggleFieldRewards, 0)));
        Assert.That(t.FindIdByUiId(0x4ee6), Is.EqualTo(GameMenuTable.FishingBookId));
    }

    [Test]
    public void AStockTableHasNeitherEntry()
    {
        var t = ExtendedTable(SurvivalXml);
        Assert.That(t.Find(GameMenuTable.FieldRewardsId), Is.Null);
        Assert.That(t.Find(GameMenuTable.FishingBookId), Is.Null);
        Assert.That(t.FindIdByUiId(0x4ee6), Is.Zero);
        Assert.That(t.UnknownNames, Is.Empty);
    }

    /// <summary>The Korean table shows the mentoring entry only while a mentoring event runs; the global RegisterGameEvents
    /// (@0x1406ea5c0 in its exe) sets no such condition.</summary>
    [Test]
    public void TheMentoringEntryNeedsItsEventInKoreaOnly()
    {
        var xml = XDocument.Parse("<ms2><menuSet type='game'><menu id='CommunityGroup'><child id='Mentoring'/></menu></menuSet></ms2>");
        string EnabledBy(bool global)
        {
            var d = new GameMenuTable(xml, _ => false, _ => true, global: global).Find(GameMenuTable.MentoringId);
            Assert.That(d, Is.Not.Null);
            return d.EnabledBy;
        }
        Assert.That(EnabledBy(false), Is.EqualTo("UIMentoringDialog::IsAvailable"));
        Assert.That(EnabledBy(true), Is.Null);
    }

    [Test]
    public void FieldRewardsNeedsItsMovie()
    {
        var t = ExtendedTable(ExtendedXml, movie: false);
        Assert.That(t.Find(GameMenuTable.FieldRewardsId), Is.Null, "an entry without a window is not shown");
        Assert.That(t.Find(GameMenuTable.FishingBookId), Is.Not.Null);
        Assert.That(t.UnknownNames, Is.EqualTo(new[] { "FieldRewards" }), "the start log names what is left out");
    }

    // ---- the field rewards entry's three locks: the data's table names it (and has its movie), the server is an extended one

    [Test]
    public void FieldRewardsIsThereOfflineAndOnAnExtendedServer()
    {
        Assert.That(RewardDashboardDialogController.Offered(null), Is.True, "no session");
        Assert.That(RewardDashboardDialogController.Offered(true), Is.True);
        Assert.That(RewardDashboardDialogController.Offered(false), Is.False, "the same data on any other server");
        Assert.That(ExtendedTable(ExtendedXml).Find(GameMenuTable.FieldRewardsId).EnabledBy, Is.EqualTo(RewardDashboardDialogController.OfferedName));
    }

    /// <summary>The extended table in the data's own menu movies: the classic menu's group and the gamepad bar's list.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void TheMenusShowFieldRewardsOnlyWhereItIsOffered(bool offered)
    {
        Packs();
        bool Enabled(GameMenuDef d) => d.EnabledBy != RewardDashboardDialogController.OfferedName || RewardDashboardDialogController.Offered(offered);
        var both = XDocument.Parse(ExtendedXml);
        both.Root.Add(XElement.Parse("<menuSet type='gamePad'><menu id='FieldRewards'/><menu id='GameGroup'><child id='FieldRewards'/><child id='FishingBook'/></menu></menuSet>"));
        var table = new GameMenuTable(both, _ => false, _ => true, _ => true);

        var classic = new GameMenuController { Table = table, EnabledBy = Enabled, FilterPasses = _ => true };
        SocialAndMenuGapTests.OpenMovie(classic, packs, NewModel());
        Assert.That(classic.Listed.Contains(GameMenuTable.FieldRewardsId), Is.EqualTo(offered), "classic");
        Assert.That(classic.Listed, Does.Contain(GameMenuTable.FishingBookId));

        long clock = 0;
        var pad = new GamePadMenuController { Table = table, EnabledBy = Enabled, FilterPasses = _ => true, Clock = () => clock };
        var h = SocialAndMenuGapTests.OpenMovie(pad, packs, NewModel());
        Assert.That(pad.PendingMenus.Contains(GameMenuTable.FieldRewardsId), Is.EqualTo(offered), "gamepad, top");
        for (int i = 0; pad.PendingMenus.Count > 0 && i < 100; i++) pad.Tick(clock += GamePadMenuController.MoveMs);
        Assert.That(PadNames(h).Contains("fieldrewards"), Is.EqualTo(offered), "gamepad, movie");
        Assert.That(PadNames(h), Does.Contain("fishingbook"));
    }

    static List<string> PadNames(UiHost h)
    {
        var names = new List<string>();
        var menus = h.Child("m_menus");
        for (int i = 0; i < (int)Rt.ToNumber(h.Get(menus, "numChildren")); i++)
        {
            var entry = h.Invoke(menus, "getChildAt", i);
            names.Add(Rt.ToString(h.Get(entry, "name")));
            if (h.Invoke(entry, "getChildByName", "m_button") is not AsObject button || h.Get(button, "dataProvider") is not AsObject dp) continue;
            for (int j = 0; j < (int)Rt.ToNumber(h.Get(dp, "length")); j++) names.Add(Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", j), "name")));
        }
        return names.Select(n => n.Replace("_event", "")).ToList();
    }

    /// <summary>Stock data (either region's) has no entry even on an extended server; data that names it has the movie too.</summary>
    [Test]
    [GameData]
    public void OnlyDataThatNamesFieldRewardsHasIt()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        bool named = XDocument.Load(new MemoryStream(Packs().Read("Xml", "table/gamemenu.xml"))).Descendants().Any(e => (string)e.Attribute("id") == "FieldRewards");
        bool movie = Packs().Exists("Resource/Gfx", RewardDashboardDialogController.MovieName + ".gfx");
        TestContext.Out.WriteLine($"named {named}, movie {movie}");
        Assert.That(t.Find(GameMenuTable.FieldRewardsId) != null, Is.EqualTo(named && movie));
        var (_, c) = Load(NewModel(), _ => true);
        Assert.That(c.Listed.Contains(GameMenuTable.FieldRewardsId), Is.EqualTo(named && movie));
        (_, c) = Load(NewModel(), d => d.EnabledBy != RewardDashboardDialogController.OfferedName);
        Assert.That(c.Listed, Does.Not.Contain(GameMenuTable.FieldRewardsId), "a stock server");
    }

    [Test]
    public void AnUnknownNameIsLeftOutAndListedOnce()
    {
        Assert.That(ExtendedTable(ExtendedXml).UnknownNames, Is.Empty);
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
    public void EveryNameOfTheDatasTableIsAnEntry()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        Assert.That(t.UnknownNames, Is.Empty);
        for (int set = 0; set < 4; set++)
            foreach (var top in t.TopItems(set))
            {
                Assert.That(top.Id, Is.Not.Zero, $"set {set}: a top entry with an unknown name");
                Assert.That(top.Children.Select(c => c.Id), Has.None.Zero, $"set {set}, group {top.Id}: a child with an unknown name");
            }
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

    /// <summary>A submenu's row names its key after a mouse and not after a finger, without a new build of the menu: the press that
    /// switches may be the one on the menu.</summary>
    [Test]
    [NonParallelizable]
    [GameData]
    public void ASubmenusRowsNameNoKeyAfterAFinger()
    {
        var model = NewModel();
        model.Keys = new KeyTable(packs, "en");
        var (h, c) = Load(model);
        List<string> Captions()
        {
            var all = new List<string>();
            foreach (var top in c.Table.TopItems().Where(i => i.Children.Count > 0))
            {
                var dp = h.Get(h.Invoke(h.Invoke(h.Child("m_menus"), "getChildByName", c.Table.Find(top.Id).Name), "getChildByName", "m_button"), "dataProvider");
                for (int i = 0; i < (int)Rt.ToNumber(h.Get(dp, "length")); i++) all.Add(Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", i), "tooltipName")));
            }
            return all;
        }
        var mouse = Captions();
        Assert.That(mouse.Any(t => t.EndsWith(']')), "no row names a key");
        try
        {
            int builds = c.Builds;
            Ms2.Formats.World.TouchWords.On = true;
            c.Update();
            var finger = Captions();
            Assert.That(finger, Has.None.EndsWith("]"));
            Assert.That(finger, Is.EqualTo(mouse.Select(t => t.EndsWith(']') ? t[..t.LastIndexOf(" [", StringComparison.Ordinal)] : t)));
            c.RefreshMenu();
            Assert.That(Captions(), Is.EqualTo(finger), "after a new build");
            Ms2.Formats.World.TouchWords.On = false;
            c.Update();
            Assert.That(Captions(), Is.EqualTo(mouse));
            Assert.That(c.Builds, Is.EqualTo(builds + 1), "the switch built the menu again");
        }
        finally { Ms2.Formats.World.TouchWords.On = false; }
    }
}
