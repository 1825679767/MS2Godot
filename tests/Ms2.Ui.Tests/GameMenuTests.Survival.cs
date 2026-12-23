using System.Xml.Linq;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Mushking Royale menu entry: definition 50 "survival" (the restored client's gameeventmanagercli.cpp:877-889) toggles the
/// lobby 0x4fc0, or the pass window 0x4fc1 with feature 160 on; with feature 158 on the game set's ContentsGroup gets the child 50
/// after its IndividualBattle child (gameeventmanagercli.cpp:408-432), once.
/// </summary>
public partial class GameMenuTests
{
    const string SurvivalXml = "<ms2><menuSet type='game'><menu id='ContentsGroup'><child id='Ranking'/><child id='IndividualBattle'/><child id='Pet'/></menu>" +
        "<menu id='CharacterGroup'/></menuSet><menuSet type='gamePad'><menu id='GamePad_ContentsGroup'><child id='SurvivalMap'/></menu></menuSet></ms2>";

    static GameMenuTable SurvivalTable(string xml, params int[] on) => new(XDocument.Parse(xml), f => on.Contains(f), _ => true);

    static int[] ChildIds(GameMenuTable t, int top) => t.FindTopItem(top).Children.Select(c => c.Id).ToArray();

    [Test]
    public void SurvivalEntryOpensTheLobbyOrThePassWindow()
    {
        Assert.That(SurvivalTable(SurvivalXml).Find(50)?.UiId, Is.EqualTo(0x4fc0));
        Assert.That(SurvivalTable(SurvivalXml, 160).Find(50)?.UiId, Is.EqualTo(0x4fc1));
        Assert.That(SurvivalTable(SurvivalXml).FindIdByUiId(0x4fc0), Is.EqualTo(50));
    }

    [Test]
    public void SurvivalChildGoesAfterIndividualBattleWithItsFeature()
    {
        var off = SurvivalTable(SurvivalXml);
        Assert.That(off.FindTopId(50), Is.EqualTo(0));
        var on = SurvivalTable(SurvivalXml, 158);
        Assert.That(on.FindTopId(50), Is.EqualTo(1002));
        Assert.That(ChildIds(on, 1002), Is.EqualTo(new[] { 29, 19, 50, 39 }));
        Assert.That(ChildIds(on, 1001), Is.Empty);
        // a group that already holds it keeps one; one without IndividualBattle gets it at its end
        var held = SurvivalTable("<ms2><menuSet type='game'><menu id='ContentsGroup'><child id='SurvivalMap'/><child id='IndividualBattle'/></menu></menuSet></ms2>", 158);
        Assert.That(ChildIds(held, 1002).Count(i => i == 50), Is.EqualTo(1));
        var end = SurvivalTable("<ms2><menuSet type='game'><menu id='ContentsGroup'><child id='Ranking'/></menu></menuSet></ms2>", 158);
        Assert.That(ChildIds(end, 1002).Last(), Is.EqualTo(50));
    }

    [Test]
    [GameData]
    public void SurvivalEntryOnTheDataSet()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        bool menu = FeatureOn(158), pass = FeatureOn(160);
        TestContext.Out.WriteLine($"feature 158 {menu}, 160 {pass}, top of 50: {t.FindTopId(50)}");
        Assert.That(t.Find(50)?.UiId, Is.EqualTo(pass ? 0x4fc1 : 0x4fc0));
        var gameSet = XDocument.Parse(System.Text.Encoding.UTF8.GetString(Packs().Read("Xml", "table/gamemenu.xml")).TrimStart('\uFEFF')).Root!
            .Elements("menuSet").Where(s => (string)s.Attribute("type") == "game");
        bool named = gameSet.Descendants().Any(e => (string)e.Attribute("id") == "SurvivalMap");
        if (menu && !named) Assert.That(t.FindTopId(50), Is.EqualTo(1002));      // else the table's own child decides
        Assert.That(t.FindTopItem(1002)?.Children.Count(c => c.Id == 50) ?? 0, Is.LessThanOrEqualTo(1));
    }
}

public partial class GameMenuTests
{
    /// <summary>The menu button draws commonResource's export_common_menu_&lt;Name&gt; (NMenuButton): the Mushking Royale entry
    /// has to name a symbol the data exports, or it draws without an icon. The other definitions without one are listed.</summary>
    [Test]
    [GameData]
    public void SurvivalEntryIconIsExported()
    {
        var packs = Packs();
        var entry = packs.List("Resource/Gfx").FirstOrDefault(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonresource", StringComparison.OrdinalIgnoreCase));
        Assert.That(entry, Is.Not.Null, "commonresource");
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        var names = new HashSet<string>(lib.Exports.Values.Concat(lib.SymbolClasses.Values), StringComparer.OrdinalIgnoreCase);
        var missing = GameMenuTable.Defs.Where(d => d.Name.Length != 0 && !names.Contains("export_common_menu_" + d.Name)).Select(d => $"{d.Id}:{d.Name}").ToList();
        TestContext.Out.WriteLine($"definitions without an export_common_menu_ symbol: [{string.Join(",", missing)}]");
        Assert.That(names.Contains("export_common_menu_" + GameMenuTable.Defs.First(d => d.Id == 50).Name), Is.True, "def 50 icon");
    }
}

public partial class GameMenuTests
{
    /// <summary>A definition whose dialog the table swaps by feature (def 50: 0x4fc0 -> the pass window 0x4fc1 with feature 160) is
    /// bound or listed as not ported under the swapped id too, so a click is never a silent no-op.</summary>
    [Test]
    public void SwappedEntryDialogsAreBoundOrListed()
    {
        var t = SurvivalTable(SurvivalXml, 158, 160);
        var unbound = GameMenuTable.Defs.Select(d => t.Find(d.Id)).Where(d => d != null && d.UiId != 0 && d.Action == null
            && !GameMenuBindings.NotPorted.ContainsKey(d.Id) && GameMenuBindings.StateOfKeyDialog(d.UiId) == GameMenuBindings.State.Unbound)
            .Select(d => $"{d.Id} {d.Name} 0x{d.UiId:x}").ToList();
        Assert.That(unbound, Is.Empty);
        Assert.That(GameMenuBindings.StateOfKeyDialog(0x4fc1), Is.EqualTo(GameMenuBindings.State.Bound));
    }
}
