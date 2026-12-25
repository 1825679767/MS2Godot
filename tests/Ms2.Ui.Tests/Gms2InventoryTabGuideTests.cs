using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The guide's inventoryTab condition (CGuideConditionInventoryTab @0x1413a7a50, unit_1413a76f0.cpp:135-141: Value ==
/// GetSelectedTab, m_194) against the inventory dialog's selected tab in the client's own numbers
/// (<see cref="InventoryController.SelectedTab"/>). The GMS2 client's tab list (@0x140d87010) numbers its tabs as the GMS2 wire
/// (mastery 9, pet 10, activeskill 11, coin 12, badge 13, survival 14, lapenshard 15, piece 16), so its guide data does too: the
/// tutorial step of guide_Tutorial_4000.xml event 4100 closes on value 11 with its arrow on the activeskill tab. Runs per data
/// set; the GMS2 numbers are taken where the game takes them (LocaleOf == "NA", HudScene's inventory build).
/// </summary>
[DataFixture]
public class Gms2InventoryTabGuideTests
{
    /// <summary>The tab names of the list (BuildTabList, InventoryController) with the view's tab of each (the KMS2 client's
    /// categories, on both clients).</summary>
    static readonly Dictionary<string, int> ViewTabOf = new(StringComparer.OrdinalIgnoreCase)
    {
        ["equip"] = 0, ["skin"] = 1, ["summon"] = 2, ["material"] = 3, ["life"] = 4, ["quest"] = 5, ["gem"] = 6, ["misc"] = 7,
        ["mastery"] = 8, ["pet"] = 9, ["activeskill"] = 10, ["coin"] = 11, ["badge"] = 12, ["lapenshard"] = 13, ["piece"] = 14,
        ["survival"] = ItemBook.SurvivalTab,
    };

    sealed class TabWorld(InventoryController inventory) : GuideWorld
    {
        public override int? InventoryTab => inventory.SelectedTab;
    }

    bool gms2;
    GuideTable table;

    /// <summary>The running data set's guide tables and client numbers (read by the data tests only).</summary>
    void Load()
    {
        var packs = new PackSet(DataSets.Dir());
        gms2 = LobbyFeatures.LocaleOf(packs) == "NA";
        table = GuideTable.Load(packs);
    }

    InventoryController Inventory() => new() { View = new InventoryView(new ItemBook()), Gms2TabIds = gms2 };

    static int Check(GuideCondition c, InventoryController inventory, string tab)
    {
        inventory.View.SelectTab(ViewTabOf[tab]);
        return c.Check(new GuideManager(new TabWorld(inventory)));
    }

    /// <summary>The event's inventoryTab conditions with the tab names its UIArrowDialog actions point at.</summary>
    IEnumerable<(string File, int Event, string Parent, XElement Condition, string[] Arrows)> TabConditions()
    {
        foreach (var f in table.Files)
        foreach (var ev in f.Events.Trees())
        {
            var arrows = ev.Descendants()
                .Where(e => string.Equals((string)e.Attribute("type"), "UIArrowDialog", StringComparison.OrdinalIgnoreCase))
                .Select(e => ((string)e.Attribute("childName") ?? "").Split('.')[^1])
                .Where(ViewTabOf.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var c in ev.Descendants("condition"))
                if (string.Equals((string)c.Attribute("type"), "inventoryTab", StringComparison.OrdinalIgnoreCase))
                    yield return (f.Path, (int?)ev.Attribute("id") ?? 0, c.Parent?.Name.LocalName ?? "", c, arrows);
        }
    }

    [Test, GameData]
    public void TutorialMiscStepClosesOnTheArrowedTab()
    {
        Load();
        var hit = TabConditions().Where(t => t.File.EndsWith("guide_Tutorial_4000.xml", StringComparison.OrdinalIgnoreCase)
            && t.Event == 4100 && t.Parent == "close").ToList();
        Assert.That(hit, Has.Count.EqualTo(1), "guide_Tutorial_4000.xml event 4100's close inventoryTab condition");
        var (_, _, _, e, arrows) = hit[0];
        Assert.That(arrows, Is.EqualTo(new[] { "activeskill" }), "the step's arrow (the data's, untouched)");
        var c = GuideCondition.Create(e);
        var inventory = Inventory();
        Assert.Multiple(() =>
        {
            if (gms2) Assert.That((int?)e.Attribute("value"), Is.EqualTo(11), "the GMS2 data's value");
            Assert.That(Check(c, inventory, "activeskill"), Is.EqualTo(1), "the arrowed activeskill tab closes the step");
            Assert.That(Check(c, inventory, "coin"), Is.EqualTo(0), "the coin tab does not");
        });
    }

    /// <summary>
    /// Every GMS2 inventoryTab condition of an event with one arrowed tab is met by that tab and by no other. One entry is the
    /// data's own: guide_Tutorial_100_SurvivalTutorial.xml event 480 waits for value 0 (equip in both clients' numbers) while its
    /// arrow points at activeskill, the same in the KMS2 data.
    /// </summary>
    [Test, GameData]
    public void EveryGms2TabConditionMatchesItsArrow()
    {
        Load();
        if (!gms2) Assert.Ignore("GMS2 data only");
        var wrong = new List<string>();
        int checkedCount = 0;
        foreach (var (file, ev, parent, e, arrows) in TabConditions())
        {
            if (arrows.Length != 1) continue;
            var c = GuideCondition.Create(e);
            var inventory = Inventory();
            var met = ViewTabOf.Keys.Where(t => t != "survival" && ApplyNot(c, Check(c, inventory, t)) == 1).ToList();
            checkedCount++;
            if (met.Count != 1 || !string.Equals(met[0], arrows[0], StringComparison.OrdinalIgnoreCase))
                wrong.Add($"{file} {ev} {parent} value={(string)e.Attribute("value")} arrow={arrows[0]} met=[{string.Join(",", met)}]");
        }
        TestContext.Out.WriteLine($"{checkedCount} arrowed inventoryTab conditions");
        Assert.That(checkedCount, Is.GreaterThanOrEqualTo(30));
        Assert.That(wrong, Is.EqualTo(new[] { "table/guide_Tutorial_100_SurvivalTutorial.xml 480 condition value=0 arrow=activeskill met=[equip]" }));
    }

    /// <summary>A condition with not="1" is met when the tab differs; undone here so "met" means the value's tab.</summary>
    static int ApplyNot(GuideCondition c, int r) => c.Not ? 1 - r : r;

    /// <summary>The KMS2 client's GetSelectedTab is the view's tab itself, every tab.</summary>
    [Test, GameData]
    public void KmsSelectedTabIsTheViewTab()
    {
        Load();
        if (gms2) Assert.Ignore("KMS data only");
        var inventory = Inventory();
        foreach (var t in ViewTabOf.Values)
        {
            inventory.View.SelectTab(t);
            Assert.That(inventory.SelectedTab, Is.EqualTo(t));
        }
    }

    /// <summary>The GMS2 numbers of every tab of the list, as the bar @0x140d87010 stores them.</summary>
    [Test]
    public void Gms2SelectedTabIsTheBarsTabIndex()
    {
        var want = new Dictionary<string, int>
        {
            ["equip"] = 0, ["skin"] = 1, ["summon"] = 2, ["material"] = 3, ["life"] = 4, ["quest"] = 5, ["gem"] = 6, ["misc"] = 7,
            ["mastery"] = 9, ["pet"] = 10, ["activeskill"] = 11, ["coin"] = 12, ["badge"] = 13, ["survival"] = 14,
            ["lapenshard"] = 15, ["piece"] = 16,
        };
        var inventory = new InventoryController { View = new InventoryView(new ItemBook()), Gms2TabIds = true };
        foreach (var (name, tab) in ViewTabOf)
        {
            inventory.View.SelectTab(tab);
            Assert.That(inventory.SelectedTab, Is.EqualTo(want[name]), name);
        }
    }

    /// <summary>The item->tab rule (@0x140344be0) for a pet (type 11) and a lapenshard (type 21): the GMS2 client files them under
    /// its tabs 10 and 15, the view's pet and lapenshard tabs (9, 13, where the KMS2 client's 10 is activeskill), and the selected
    /// tab answers with the bar's number again.</summary>
    [TestCase(11, "pet", 10)]
    [TestCase(21, "lapenshard", 15)]
    public void Gms2ItemLandsInItsTab(int type, string tab, int gms2Tab)
    {
        int wire = ItemData.Gms2InventoryTabOf(type, 0, 0, 0, false, true);
        Assert.That(wire, Is.EqualTo(gms2Tab));
        Assert.That(Gms2InventoryTab.FromWire(wire), Is.EqualTo(ViewTabOf[tab]));
        var inventory = new InventoryController { View = new InventoryView(new ItemBook()), Gms2TabIds = true };
        inventory.View.SelectTab(Gms2InventoryTab.FromWire(wire));
        Assert.That(inventory.SelectedTab, Is.EqualTo(wire));
    }
}
