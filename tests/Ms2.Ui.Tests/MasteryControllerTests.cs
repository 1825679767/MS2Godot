using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIMasteryDialog's slot and type mapping (GetTypeForSlot), the craft box's required items and the craft gates
/// (CMasteryManager::FUN_140b6d470's precheck, the count input and the hit that cancels the cast).</summary>
[DataFixture]
public class MasteryControllerTests
{
    [TestCase(0, 3), TestCase(1, 5), TestCase(2, 4), TestCase(3, 6), TestCase(4, 8), TestCase(5, 7), TestCase(6, 9),
     TestCase(7, 10), TestCase(8, 0), TestCase(9, 0xb), TestCase(0xe, 0)]
    public void TypeForSlotFollowsTheClient(int slot, int type) => Assert.That(MasteryController.TypeForSlot(slot), Is.EqualTo(type));

    [Test]
    public void CraftBoxKeepsItsRequiredItems()
    {
        var box = new MessageBoxData(0x23);
        box.SetRequiredItems(new[] { (1, 0, 2), (3, 1, 4) });
        Assert.That(box.RequiredItems, Is.EqualTo(new[] { (1, 0, 2), (3, 1, 4) }));
        box.SetRequiredItems(new[] { (5, 0, 1) });
        Assert.That(box.RequiredItems, Has.Count.EqualTo(1));
    }

    // ---- the craft gates -----------------------------------------------------------------------------------------

    const int Pass = 70000005, NeedMastery = 70000001, NeedQuest = 70000002, NeedMeso = 70000003, NeedItem = 70000004;

    /// <summary>The five precheck cases and a recipe that passes it. Type 7 (blacksmithing) is at main tab 1.</summary>
    static MasteryRecipeTable Table()
    {
        string Row(int id, string attrs) =>
            $"<receipe id='{id}' masteryType='7' rewardItem1='20000004,1,1' {attrs}/>";
        var doc = XDocument.Parse("<ms2receipe>"
            + Row(NeedMastery, "requireMastery='100'")
            + Row(NeedQuest, "requireQuest='1234'")
            + Row(NeedMeso, "requireMeso='5000'")
            + Row(NeedItem, "requireItem1='20000004:0,0,3'")
            + Row(Pass, "")
            + "</ms2receipe>");
        return new MasteryRecipeTable(doc);
    }

    /// <summary>A controller with the tables, the recipe rows and a host that carries the model (no movie).</summary>
    static MasteryController Make(out UiModel model, out List<MessageBoxData> boxes, out List<string> notices)
    {
        var d = DataSets.Dir();
        var tables = new GameTables(new PackSet(d), "en");
        model = new UiModel(tables) { HasLocalPlayer = true };
        model.Player.Mesos = 100;
        var c = new MasteryController { Table = Table(), Data = new MasteryData() };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject(),
        };
        new UiHost(new Player(new Runtime(), layout), c, model);
        boxes = new();
        notices = new();
        c.ShowBox = boxes.Add;
        c.Notice = notices.Add;
        return c;
    }

    /// <summary>CStringTable's numbered tables (FUN_141814310, stringtable.cpp:1104): a written \n in a text is a line break,
    /// so no recipe description (table 0x30) shows the two characters.</summary>
    [Test]
    [GameData]
    public void RecipeDescriptionsBreakTheirLines()
    {
        var packs = new PackSet(DataSets.Dir());
        var tables = new GameTables(packs, "en");
        var doc = XDocument.Parse(PackXml.Text(packs.Read("Xml", $"string/{Ms2.Formats.World.GameStrings.Folder(packs, "en")}/stringmasteryreceipedesc.xml")));
        var written = doc.Descendants("key").Where(k => ((string)k.Attribute("name") ?? "").Contains("\\n"))
            .Select(k => (long)k.Attribute("id")).Distinct().ToList();
        Assert.That(written, Is.Not.Empty, "the data has descriptions of more than one line");
        Assert.Multiple(() =>
        {
            foreach (long id in written)
                Assert.That(tables.StringTableText(0x30, id), Does.Contain("\n").And.Not.Contain("\\n"), $"recipe {id}");
        });
    }

    /// <summary>GetRecipeStateText (uimasterydialog.cpp:1605-1617): in a house field a production recipe's text is the home word and
    /// the success text; the word is "my home" or "other's home" for types 5 and 6 and empty for the other production types.</summary>
    [Test]
    [GameData]
    public void ProductionRecipesInAHouseFieldStartWithTheHomeWord()
    {
        var c = Make(out var model, out _, out _);
        string Row(int id, int type) => $"<receipe id='{id}' masteryType='{type}' rewardItem1='20000004,1,1'/>";
        c.Table = new MasteryRecipeTable(XDocument.Parse("<ms2receipe>" + Row(50000001, 5) + Row(60000001, 6) + Row(30000001, 3) + "</ms2receipe>"));
        bool home = false, mine = false;
        c.HomeField = () => home; c.MyHome = () => mine;
        var method = typeof(MasteryController).GetMethod("RecipeStateText", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        string Common(string key) => model.Tables.Common(key) ?? "";
        string State(int id) => (string)method.Invoke(c, new object[] { c.Table.Find(id) })!;
        string Success(int id) => c.Table.SuccessDescription(c.Table.Type(id), id, true, c.Data.Gathering, Common);
        string myHome = Common("s_mastery_myhome"), otherHome = Common("s_mastery_otherhome");
        // both words carry feature MagicScroll01 (empty while it is off) and the GMS2 data has neither: the house-field shape
        // (" " + success for type 3) is asserted on every set, the own/other split wherever the words differ
        Assert.That(myHome == otherHome, Is.EqualTo(myHome.Length == 0), "the two home words differ whenever the data has them");

        foreach (int id in new[] { 50000001, 60000001, 30000001 })
            Assert.That(State(id), Is.EqualTo(Success(id)), $"recipe {id} outside a house field is the success text alone");

        home = true;
        mine = true;
        Assert.That(State(50000001), Is.EqualTo(myHome + " " + Success(50000001)), "type 5 in the own house");
        Assert.That(State(60000001), Is.EqualTo(myHome + " " + Success(60000001)), "type 6 in the own house");
        Assert.That(State(30000001), Is.EqualTo(" " + Success(30000001)), "type 3 in a house: an empty home word");
        mine = false;
        Assert.That(State(50000001), Is.EqualTo(otherHome + " " + Success(50000001)), "type 5 in another house");
        Assert.That(State(60000001), Is.EqualTo(otherHome + " " + Success(60000001)), "type 6 in another house");
    }

    [TestCase(0, MasteryController.CraftBlock.NoPlayer)]
    [TestCase(NeedMastery, MasteryController.CraftBlock.Mastery)]
    [TestCase(NeedQuest, MasteryController.CraftBlock.Quest)]
    [TestCase(NeedMeso, MasteryController.CraftBlock.Meso)]
    [TestCase(NeedItem, MasteryController.CraftBlock.Item)]
    [TestCase(Pass, MasteryController.CraftBlock.None)]
    [GameData]
    public void PrecheckFollowsCMasteryManager(int id, MasteryController.CraftBlock expected)
    {
        var c = Make(out var model, out _, out _);
        if (id == 0) model.HasLocalPlayer = false;
        Assert.That(c.CraftBlocked(id), Is.EqualTo(expected));
    }

    /// <summary>The field's gathering marks ask the precheck before the dialog's movie was ever loaded (no host): it reads
    /// the HUD's model then, and without one it is "no player".</summary>
    [TestCase(0, MasteryController.CraftBlock.NoPlayer)]
    [TestCase(NeedMastery, MasteryController.CraftBlock.Mastery)]
    [TestCase(NeedMeso, MasteryController.CraftBlock.Meso)]
    [TestCase(Pass, MasteryController.CraftBlock.None)]
    [GameData]
    public void ThePrecheckRunsWithoutTheDialogsMovie(int id, MasteryController.CraftBlock expected)
    {
        var tables = new GameTables(new PackSet(DataSets.Dir()), "en");
        var model = new UiModel(tables) { HasLocalPlayer = id != 0 };
        model.Player.Mesos = 100;
        var c = new MasteryController { Table = Table(), Data = new MasteryData(), World = () => model };
        Assert.That(c.CraftBlocked(id == 0 ? Pass : id), Is.EqualTo(expected));
        Assert.That(new MasteryController { Table = Table() }.CraftBlocked(Pass), Is.EqualTo(MasteryController.CraftBlock.NoPlayer));
    }

    /// <summary>The HUD's ItemCount (InventoryCount) makes the precheck refuse an ingredient bound to another character,
    /// as FUN_140a5f180's CanUseItem test does.</summary>
    [Test]
    [GameData]
    public void AnUnusableIngredientBlocksTheCraft()
    {
        var c = Make(out var model, out var boxes, out var notices);
        var bag = new List<Ms2.Net.Packets.EquipItem>();
        c.ItemCount = id => InventoryCount.ById(bag, model.Tables.Items, id, 0, 100, 1000);
        c.Table = new MasteryRecipeTable(XDocument.Parse(
            "<ms2receipe><receipe id='70000010' masteryType='7' requireItem1='20000004:0,0,1' rewardItem1='20000004,1,1'/></ms2receipe>"));
        bag.Add(new Ms2.Net.Packets.EquipItem { Id = 20000004, Rarity = 1, Amount = 1,
            Transfer = { HasBinding = true, BindingId = 999 } });
        Assert.That(c.CraftBlocked(70000010), Is.EqualTo(MasteryController.CraftBlock.Item));
        c.OpenCraftBox(70000010);
        Assert.That(boxes, Is.Empty, "no box for the unusable ingredient");
        Assert.That(notices, Has.Count.EqualTo(1));
        bag[0].Transfer.BindingId = 100;                       // now the character's own
        Assert.That(c.CraftBlocked(70000010), Is.EqualTo(MasteryController.CraftBlock.None));
    }

    [Test]
    [GameData]
    public void ThePrecheckBlocksTheCraftBoxAndShowsItsNotice()
    {
        var c = Make(out _, out var boxes, out var notices);
        foreach (int id in new[] { NeedMastery, NeedQuest, NeedMeso, NeedItem })
        {
            c.OpenCraftBox(id);
            Assert.That(boxes, Is.Empty, $"recipe {id}: no box");
            Assert.That(notices, Has.Count.EqualTo(1), $"recipe {id}: one notice");
            Assert.That(notices[0], Is.Not.Null, $"recipe {id}: a notice text");
            notices.Clear();
        }
        c.OpenCraftBox(Pass);
        Assert.That(boxes, Has.Count.EqualTo(1), "the recipe that passes the precheck opens its box");
        Assert.That(notices, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnEmptyCountQueuesNoCast()
    {
        var c = Make(out _, out var boxes, out _);
        c.OpenCraftBox(Pass);
        Assert.That(boxes, Has.Count.EqualTo(1));
        c.CountInput = _ => "";                   // the box's input left empty
        boxes[0].Callback(0, boxes[0]);
        Assert.That(c.CraftState.Total, Is.Zero, "no count, no total, no cast");
        c.Process(1_000);
        Assert.That(c.CraftState.Total, Is.Zero, "the frame loop starts no cast without a total");
    }

    /// <summary>GetMaxCraftCount (@0x140eb6d40): 0 without the recipe and 0 when the mesos do not cover one craft.</summary>
    [Test]
    [GameData]
    public void TheCraftableCountIsZeroWhenNothingCanBeCrafted()
    {
        var c = Make(out var model, out _, out _);
        Assert.That(c.MaxCraftCount(Pass), Is.EqualTo(1000), "no meso or ingredient limit in the row");
        Assert.That(c.MaxCraftCount(999), Is.Zero, "no recipe, no count");
        c.Table = new MasteryRecipeTable(XDocument.Parse("<ms2receipe><receipe id='70000009' masteryType='7' requireMeso='5000' rewardItem1='20000004,1,1'/></ms2receipe>"));
        model.Player.Mesos = 100;
        Assert.That(c.MaxCraftCount(70000009), Is.Zero, "100 mesos do not cover a 5000 meso craft");
    }

    /// <summary>A craft of two, queued from the count box (the count hook stands in for the box's text input).</summary>
    static void StartCraft(MasteryController c, List<MessageBoxData> boxes, string count = "2")
    {
        c.CountInput = _ => count;
        c.OpenCraftBox(Pass);
        Assert.That(boxes, Has.Count.EqualTo(1), "the box of the passing recipe");
        boxes[0].Callback(0, boxes[0]);
    }

    [Test]
    [GameData]
    public void AHitCancelsTheCast()
    {
        var c = Make(out _, out var boxes, out _);
        var sent = new List<int>();
        c.SendCraft += sent.Add;
        StartCraft(c, boxes);
        c.OnDamaged(-1);                          // OnDamagedMyPC: a negative total damage is a hit
        Assert.That(c.CraftState.Total, Is.Zero, "the hit reset the craft");
        c.OnCastingFinished();
        Assert.That(sent, Is.Empty, "the hit cancelled the craft before it finished");
    }

    [Test]
    [GameData]
    public void HealingAndNoHitLeaveTheCastRunning()
    {
        var c = Make(out _, out var boxes, out _);
        var sent = new List<int>();
        c.SendCraft += sent.Add;
        StartCraft(c, boxes);
        c.OnDamaged(0);                           // no damage (a heal record)
        Assert.That(c.CraftState.Total, Is.EqualTo(2), "the craft still has its total");
        c.OnCastingFinished();
        Assert.That(sent, Is.EqualTo(new[] { Pass }), "the first craft of two goes out");
    }

    /// <summary>The movie's main tab gate (onCraftOk is main tab 1's): tab 0 never opens a box.</summary>
    [Test]
    [GameData]
    public void TheCraftBoxIsMainTabOnesAlone()
    {
        var d = DataSets.Dir();
        var packs = new PackSet(d);
        var src = TestData.Movies(packs);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        model.Player.Mesos = 100;
        var c = new MasteryController { Table = Table(), Data = new MasteryData() };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        var tab = h.Child("m_mainTab");
        Assert.That(tab, Is.Not.Null);
        h.Invoke(tab, "setSelectedButtonByIndex", 0);
        Assert.That(Rt.ToInt32(h.Get(tab, "selectedIndex")), Is.EqualTo(0));
        c.OnCallback("onCraftOk", new object[] { Pass });
        Assert.That(boxes, Is.Empty, "main tab 0 has no craft box");
        h.Invoke(tab, "setSelectedButtonByIndex", 1);
        Assert.That(Rt.ToInt32(h.Get(tab, "selectedIndex")), Is.EqualTo(1));
        c.OnCallback("onCraftOk", new object[] { Pass });
        Assert.That(boxes, Has.Count.EqualTo(1), "main tab 1 opens it");
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
    }
    /// <summary>
    /// CMasteryManager::GetTotalClaimableRewardLevels (masterymanager.cpp:78) reads the local player from the world, not the dialog:
    /// the game menu asks for it (FUN_141938ae0(0x4f1e)) before the mastery movie was ever loaded, as on a window relayout. Without
    /// a host it counts on the HUD's model, as the loaded dialog does; without a local player it is 0 (masterymanager.cpp:90).
    /// </summary>
    [Test]
    [GameData]
    public void ClaimableCountWorksBeforeTheMovieLoads()
    {
        var d = DataSets.Dir();
        var tables = new GameTables(new PackSet(d), "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var data = new MasteryData();
        Array.Fill(data.Exp, uint.MaxValue - 1);       // every grade reached, none received
        var world = model;
        var closed = new MasteryController { Table = tables.MasteryRecipes, Data = data, World = () => world };
        var hosted = new MasteryController { Table = tables.MasteryRecipes, Data = data };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject(),
        };
        new UiHost(new Player(new Runtime(), layout), hosted, model);
        int n = hosted.TotalClaimableRewardLevels();
        Assert.That(n, Is.GreaterThan(0), "the data has grade rewards for the default job");
        Assert.That(closed.TotalClaimableRewardLevels(), Is.EqualTo(n), "no host: the HUD's model");
        world = new UiModel(tables) { HasLocalPlayer = false };
        Assert.That(closed.TotalClaimableRewardLevels(), Is.EqualTo(0), "a relayout's new model, not the first one");
        world = model;
        model.HasLocalPlayer = false;
        Assert.That(closed.TotalClaimableRewardLevels(), Is.EqualTo(0), "no local player");
        Assert.That(new MasteryController { Table = tables.MasteryRecipes, Data = data }.TotalClaimableRewardLevels(), Is.EqualTo(0),
                    "no model at all");
    }

    /// <summary>
    /// CMasteryManager::GetTotalClaimableRewardLevels (masterymanager.cpp:78) counts the housing grades (FUN_140930e10) with the
    /// types; main tab 2's housing sub-tab lists with UIMasteryDialog_renderer_housing (FUN_140eb2c40) and its slot shows the
    /// item tooltip ("housingSlot", uimasterydialog.cpp GetTooltip).
    /// </summary>
    [Test]
    [GameData]
    public void TheHousingGradesCountAndTheHousingTabUsesItsRendererAndTooltip()
    {
        var d = DataSets.Dir();
        var p = new PackSet(d);
        var tables = GameTables.Shared(p, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var data = new MasteryData();
        var none = new MasteryController { Table = tables.MasteryRecipes, Data = data, World = () => model };
        var two = new MasteryController { Table = tables.MasteryRecipes, Data = data, World = () => model, HousingClaimable = () => 2 };
        Assert.That(two.TotalClaimableRewardLevels(), Is.EqualTo(none.TotalClaimableRewardLevels() + 2), "the housing grades count");

        var ms = TestData.Movies(p);
        var (rt, pl) = ms.Open(two.Movie, r => r.Budget = 40_000_000, two.Libraries);
        var host = new UiHost(pl, two, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) pl.Tick();
        host.Invoke(host.Child("m_mainTab"), "setSelectedButtonByIndex", 2);
        two.OnCallback("onSelectCategory", new object[] { 2 });
        host.Set(host.Child("m_subTab"), "selectedIndex", 0);
        two.OnCallback("onSelectMastery", new object[] { 0 });
        Assert.That(Rt.ToString(host.Get(host.Child("m_objectList"), "itemRenderer")), Does.Contain("renderer_housing"));
        int item = tables.Housing.Rows.First().ItemId;
        Assert.That(two.GetTooltip(new object[] { "housingSlot", (uint)item }), Is.Not.Null, "the housing slot's item tooltip");
    }

    [Test]
    [GameData]
    public void MainTab2PopulatesHousingCategoriesFurniturePageAndPetTaming()
    {
        var d = DataSets.Dir();
        var p = new PackSet(d);
        var tables = GameTables.Shared(p, "en");
        var ms = TestData.Movies(p);
        var interior = new Ms2.Formats.World.MasteryInteriorTable(p);
        var housing = new HousingState();
        housing.Apply(new Ms2.Net.Packets.ResponseCubeHousingGrade(true, 0, 2, 50, Array.Empty<int>()));
        var model = new UiModel(tables) { HasLocalPlayer = true };
        model.Features.Add(0xdb);
        model.Features.Add(0x8d);
        var data = new MasteryData();
        var c = new MasteryController
        {
            Table = tables.MasteryRecipes,
            Data = data,
            MasteryInterior = () => interior,
            Housing = () => housing,
            HousingItems = () => tables.Housing,
            HousingClaimable = () => housing.ClaimableGrades(interior, tables.Items.Get, model.Player.JobGroup),
        };
        var (rt, pl) = ms.Open(c.Movie, r => r.Budget = 40_000_000, c.Libraries);
        var host = new UiHost(pl, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) pl.Tick();

        // TotalClaimableRewardLevels includes housing claimable grades
        Assert.That(c.TotalClaimableRewardLevels(), Is.GreaterThanOrEqualTo(c.HousingClaimable()));

        // Switch to main tab 2, sub-tab 0 (housing, slot 8)
        var mainTab = host.Child("m_mainTab");
        host.Invoke(mainTab, "setSelectedButtonByIndex", 2);
        c.OnCallback("onSelectCategory", new object[] { 2 });
        var subTab = host.Child("m_subTab");
        host.Set(subTab, "selectedIndex", 0);
        c.OnCallback("onSelectMastery", new object[] { 0 });

        var list = host.Child("m_objectList");
        Assert.That(c.MainTabIndex(), Is.EqualTo(2), "main tab 2");
        Assert.That(c.SubTabIndex(), Is.EqualTo(0), "sub tab 0");
        var ir = host.Get(list, "itemRenderer");
        Assert.That(Rt.ToString(ir), Does.Contain("UIMasteryDialog_renderer_housing").Or.Contain("renderer_housing"),
            $"itemRenderer={ir}, itemRendererName={host.Get(list, "itemRendererName")}, rowHeight={host.Get(list, "rowHeight")}, dpLen={host.Get(host.Get(list, "dataProvider"), "length")}");
        if (model.IsFeatureEnabled(0xdb) && tables.CubeInteriors is { BonusCategories.Count: > 0 } ci)
        {
            int cat = ci.BonusCategories[0];
            var rows = tables.Housing.ByCategory(cat);
            c.OnCallback("onSelectList", new object[] { cat });
            // Housing item sort & unlock check
            var unlockedMerat = new Ms2.Formats.World.HousingTable.Row { ItemId = 1, CategoryIndex = cat, MoneyType = 3, Price = 999, InteriorLevel = 99 };
            var lockedHigh = new Ms2.Formats.World.HousingTable.Row { ItemId = 2, CategoryIndex = cat, MoneyType = 1, Price = 10, InteriorLevel = 99 };
            Assert.That(c.IsHousingItemUnlocked(unlockedMerat), Is.True, "moneyType 3 is always unlocked");
            Assert.That(c.IsHousingItemUnlocked(lockedHigh), Is.False, "grade below interiorLevel is locked");
            Assert.That(c.CompareHousingItems(unlockedMerat, lockedHigh), Is.LessThan(0), "unlocked sorts before locked");
            if (rows.Count > 0)
            {
                var tip = c.GetTooltip(new object[] { "housingSlot", (uint)rows[0].ItemId });
                Assert.That(tip, Is.Not.Null, "housingSlot tooltip fills item tooltip");
            }
        }

        // Switch to sub-tab 1 (pet taming, slot 9, type 0xb) when feature 0x8d is enabled
        if (model.IsFeatureEnabled(0x8d))
        {
            host.Set(subTab, "selectedIndex", 1);
            c.OnCallback("onSelectMastery", new object[] { 1 });
            Assert.That(Rt.ToString(host.Get(list, "itemRenderer")), Does.Contain("UIMasteryDialog_renderer_mastery"));
        }
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void EquipmentAbilityRateScalesProductionYieldAndCraftMasteryPoints()
    {
        var d = DataSets.Dir();
        var tables = new GameTables(new PackSet(d), "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var data = new MasteryData();
        var rates = new Dictionary<int, float>();
        var c = new MasteryController
        {
            Table = tables.MasteryRecipes,
            Data = data,
            World = () => model,
            AbilityRate = type => rates.GetValueOrDefault(type),
        };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject(),
        };
        new UiHost(new Player(new Runtime(), layout), c, model);

        // Production types 3..6 -> abilities 0x43, 0x47, 0x44, 0x48 (capped at +100%, uimasterydialog.cpp:1640-1656)
        foreach (var (mType, saType) in new[] { (3, 0x43), (4, 0x47), (5, 0x44), (6, 0x48) })
        {
            Assert.That(MasteryController.YieldAbilityType(mType), Is.EqualTo(saType));
            var rec = tables.MasteryRecipes.Recipes(mType).FirstOrDefault(r => r.Rewards.Count > 0 && r.Rewards[0].Count > 0);
            if (rec == null) continue;
            var rew = new Ms2.Ui.Items.MasteryRecipeTable.Reward(rec.Rewards[0].ItemId, rec.Rewards[0].Rank, 10);
            data.Exp[mType] = rec.RequireMastery;
            rates.Clear();
            int baseCount = c.AdjustedCount(rec, rew);
            rates[saType] = 0.5f;
            Assert.That(c.AdjustedCount(rec, rew), Is.EqualTo(MasteryController.ScaleByRate(baseCount, 1.5f)));
            rates[saType] = 2.5f;
            Assert.That(c.AdjustedCount(rec, rew), Is.EqualTo(MasteryController.ScaleByRate(baseCount, 2.0f)), "yield bonus capped at 1.0");
        }

        // Manufacturing types 7..10 -> abilities 0x45, 0x46, 0x49, 0x4a (uimasterydialog.cpp:1739-1753)
        foreach (var (mType, saType) in new[] { (7, 0x45), (8, 0x46), (9, 0x49), (10, 0x4a) })
        {
            Assert.That(MasteryController.MasteryPointAbilityType(mType), Is.EqualTo(saType));
            var rec = tables.MasteryRecipes.Recipes(mType).FirstOrDefault(r => tables.MasteryRecipes.Factor(r.Id, r.RequireMastery) > 0);
            if (rec == null) continue;
            data.Exp[mType] = rec.RequireMastery;
            rates.Clear();
            int basePts = c.RewardMasteryPoints(rec);
            Assert.That(basePts, Is.GreaterThan(0));
            rates[saType] = 0.25f;
            Assert.That(c.RewardMasteryPoints(rec), Is.EqualTo(MasteryController.ScaleByRate(basePts, 1.25f)));
        }
    }
}
