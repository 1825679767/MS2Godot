using System.Numerics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Maple Guide handicraft chain (table/guide_mapleguide.xml events 60610-60640, quest 90000590, item 33000004 type 16),
/// ItemBook HasItemOfType / HasItemWithIconCode (Unk_Inventory::HasItemOfType @0x140a60ad0,
/// Unk_Inventory::HasItemWithIconCode @0x140a60d70, inventory.cpp:1010-1047; CGuideConditionExistItem::vfunc_3
/// @0x1413a9480, unit_1413a8370.cpp:398-407), whole-list census of every arrow target across all Maple Guide categories,
/// and 0 B/frame allocation guard for steady-state guide arrow updates.
/// </summary>
[DataFixture]
public class MapleGuideArrowCensusTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static (PackSet Packs, MovieSource Src, GameTables Tables, UiModel Model) Env()
    {
        var packs = packsBySet.Value ??= TestData.Packs(DataSets.Dir());
        var src = srcBySet.Value ??= TestData.Movies(packs);
        var tables = tablesBySet.Value ??= GameTables.Shared(packs, "en");
        var model = new UiModel(tables)
        {
            HasLocalPlayer = true,
            FeatureEnabledByName = name => LobbyFeatures.IsEnabled(packs, name),
        };
        return (packs, src, tables, model);
    }

    static UiHost LoadMovie(MovieSource src, UiController ctrl, UiModel model, double w = 1280, double h = 720)
    {
        var (rt, p) = src.Open(ctrl.Movie, r => r.Budget = 20_000_000);
        p.StageW = w;
        p.StageH = h;
        var host = new UiHost(p, ctrl, model);
        Assert.That(host.Load(), Is.True, ctrl.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 8; i++) p.Tick();
        return host;
    }

    static void HoverGameMenuGroup(UiHost menuHost, string groupName)
    {
        var grp = ((AsContainer)menuHost.Entity).Children
            .SelectMany(k => k is AsContainer mc ? mc.Children : Enumerable.Empty<AsDisplayObject>())
            .FirstOrDefault(k => k.InstanceName == groupName);
        Assert.That(grp, Is.Not.Null, $"GameMenuDialog group '{groupName}'");
        var btn = ((AsContainer)grp).Children.FirstOrDefault(k => k.InstanceName == "m_button");
        Assert.That(btn, Is.Not.Null, $"GameMenuDialog '{groupName}.m_button'");
        var gb = grp.GetBounds(null);
        for (double y = gb.Y; y < gb.Y + gb.H; y += 2)
        for (double x = gb.X; x < gb.X + gb.W; x += 2)
            for (var t = menuHost.Player.MouseTarget(x, y); t != null; t = t.Parent)
                if (t == btn)
                {
                    menuHost.Player.MouseMove(x + 1, y + 1);
                    for (int i = 0; i < 10; i++) menuHost.Player.Tick();
                    return;
                }
        Assert.Fail($"could not hit GameMenuDialog '{groupName}.m_button'");
    }

    [Test]
    public void ItemBookHasItemOfTypeAndIconCodeAndZeroAlloc()
    {
        var inv = new ItemBook();
        inv.Apply(new ItemMessage.Add(new EquipItem { Uid = 1, Id = 33000004, Amount = 10, ExpiryTime = 0 }));
        inv.Apply(new ItemMessage.Add(new EquipItem { Uid = 2, Id = 99990001, Amount = 1, ExpiryTime = 500 }));

        Func<int, int> typeOf = static id => id == 33000004 ? 16 : id == 99990001 ? 22 : 0;
        Func<int, int> iconOf = static id => id == 33000004 ? 9 : id == 99990001 ? 35 : 0;

        Assert.That(inv.HasItemOfType(16, typeOf, 1000), Is.True);
        Assert.That(inv.HasItemOfType(15, typeOf, 1000), Is.False);
        Assert.That(inv.HasItemOfType(22, typeOf, 400), Is.True, "unexpired item matches");
        Assert.That(inv.HasItemOfType(22, typeOf, 500), Is.False, "expired item ignored (CItem::FUN_140528980)");

        Assert.That(inv.HasItemWithIconCode(9, iconOf, 1000), Is.True);
        Assert.That(inv.HasItemWithIconCode(36, iconOf, 1000), Is.False);
        Assert.That(inv.HasItemWithIconCode(35, iconOf, 400), Is.True, "unexpired icon item matches");
        Assert.That(inv.HasItemWithIconCode(35, iconOf, 500), Is.False, "expired icon item ignored");

        // Warm-up + 0 B allocation check (runs on guide ticks)
        _ = inv.HasItemOfType(16, typeOf, 1000);
        _ = inv.HasItemWithIconCode(9, iconOf, 1000);
        long typeAlloc = Alloc.Least(() => { for (int i = 0; i < 64; i++) inv.HasItemOfType(16, typeOf, 1000); });
        long iconAlloc = Alloc.Least(() => { for (int i = 0; i < 64; i++) inv.HasItemWithIconCode(9, iconOf, 1000); });
        Assert.That(typeAlloc, Is.EqualTo(0), "HasItemOfType must allocate 0 B");
        Assert.That(iconAlloc, Is.EqualTo(0), "HasItemWithIconCode must allocate 0 B");
    }

    sealed class HandicraftWorld(ItemBook inv, GameTables tables, GuideEventController pane, GameMenuController menu, MasteryController mastery) : GuideWorld
    {
        public uint Time = 1000;
        public bool MasteryIsOpen;
        public bool QuestSatisfied;
        public bool WireHasItemOfType = true;
        public override uint Now => Time;
        public override long ServerTime => 1000;
        public override int SceneId => 0x620000c;
        public override int SubSceneId => 0x620001d;
        public override bool HasPlayer => true;
        public override int FieldId => 52000057;
        public override IGuideEventPane Pane => pane;
        public override bool IsQuestActive(int questId) => questId == 90000590;
        public override bool IsQuestComplete(int questId) => questId == 90000590 && QuestSatisfied;
        public override bool HasItemCount(int itemId, int count) => inv.CountById(itemId, 0) >= count;
        public override bool HasItemOfType(int itemType) =>
            WireHasItemOfType && inv.HasItemOfType(itemType, id => tables.Items.Get(id)?.Type ?? 0, ServerTime);
        public override bool? MenuExpanded(string name) => menu.IsMenuExpanded(name);
        public override int? MasteryMainTab => MasteryIsOpen ? mastery.MainTabIndex() : -1;
        public override int? MasterySubTab => MasteryIsOpen ? mastery.SubTabIndex() : -1;
        public override GuideDialog FindDialog(string name) => GuideDialogLookup.Resolve(name, n =>
        {
            if (string.Equals(n, "GameMenuDialog", StringComparison.OrdinalIgnoreCase)) return GuideControllerDialog.Of(menu);
            if (MasteryIsOpen && string.Equals(n, "MasteryDialog", StringComparison.OrdinalIgnoreCase)) return GuideControllerDialog.Of(mastery);
            return null;
        });
    }

    [Test]
    [GameData]
    public void HandicraftGuideChainOpensArrowsAndCompletesHeroRingStep()
    {
        var (packs, src, tables, model) = Env();
        var item33000004 = tables.Items.Get(33000004);
        Assert.That(item33000004, Is.Not.Null, "handicraft guide material 33000004");
        Assert.That(item33000004.Type, Is.EqualTo(16), "item 33000004 has ItemData.Type 16");

        var menu = new GameMenuController { Table = GameMenuTable.Load(packs, model.IsFeatureEnabled), EnabledBy = _ => true, FilterPasses = _ => true };
        var menuHost = LoadMovie(src, menu, model);
        var mastery = new MasteryController { Table = tables.MasteryRecipes };
        var masteryHost = LoadMovie(src, mastery, model);

        bool masteryOpen = false;
        var pane = new GuideEventController
        {
            Strings = GuideStrings.Shared(packs, "en"),
            DialogOfName = n =>
            {
                if (string.Equals(n, "GameMenuDialog", StringComparison.OrdinalIgnoreCase)) return GuideControllerDialog.Of(menu);
                if (masteryOpen && string.Equals(n, "MasteryDialog", StringComparison.OrdinalIgnoreCase)) return GuideControllerDialog.Of(mastery);
                return null;
            },
            TopDialogName = () => masteryOpen ? "MasteryDialog" : null,
            GameMenuChildPos = (el, clip) => GameMenuController.MenuChildPos(menu.Table, el, clip),
        };
        var paneHost = LoadMovie(src, pane, model);

        var inv = new ItemBook();
        inv.Apply(new ItemMessage.Add(new EquipItem { Uid = 1001, Id = 33000004, Amount = 10 }));

        var world = new HandicraftWorld(inv, tables, pane, menu, mastery);
        var guide = new GuideManager(world);
        guide.Load(GuideTable.Load(packs));
        guide.ReceiveStates(new GuideRecordIn(Array.Empty<(int, int)>(), 0));
        guide.QueueOccurrence(GuideOccurrence.FieldId, 52000057);
        guide.QueueOccurrence(GuideOccurrence.QuestProgress, 90000590);

        void Step(int ticks = 2)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.Time += 300;
                guide.OwnPcTick();
                paneHost.Player.Tick();
                pane.Process();
            }
        }

        // Without HasItemOfType (the old stub), 60610 never opens.
        world.WireHasItemOfType = false;
        Step(3);
        Assert.That(guide.FindEntity(60610).State, Is.EqualTo(0), "60610 stays closed when HasItemOfType is stubbed false");
        Assert.That(pane.ArrowPosition(60610), Is.Null);

        // With HasItemOfType wired (Unk_Inventory::HasItemOfType @0x140a60ad0), 60610 opens and arrow 60610 resolves on m_menus.gamegroup.
        world.WireHasItemOfType = true;
        guide.QueueOccurrence(GuideOccurrence.FieldId, 52000057);
        Step(1);
        Assert.That(guide.FindEntity(60610).State, Is.EqualTo(2), "60610 opens once ExistItem(33000004, type 16) holds");
        Assert.That(pane.ArrowPosition(60610), Is.Not.Null, "arrow 60610 points at GameMenuDialog.m_menus.gamegroup");

        // Next tick: 60611 opens via guideOpen(60610), shows summary 60611 and registers arrow 60612 on m_menus.mastery.m_button.
        Step(2);
        Assert.That(guide.FindEntity(60611).State, Is.GreaterThanOrEqualTo(1), "60611 opens on guideOpen(60610)");
        Assert.That(pane.ArrowPosition(60612), Is.Null, "arrow 60612 stays hidden until gamegroup dropdown opens");

        // Hover gamegroup: 60610 closes (menuExpand) and arrow 60612 resolves to the moved mastery button.
        HoverGameMenuGroup(menuHost, "gamegroup");
        Assert.That(menu.IsMenuExpanded("gamegroup"), Is.True, "gamegroup dropdown expanded");
        Step(2);
        Assert.That(guide.IsCleared(60610), Is.True, "60610 clears on menuExpand(gamegroup)");
        Assert.That(pane.ArrowPosition(60612), Is.Not.Null, "arrow 60612 points at GameMenuDialog.m_menus.mastery.m_button");

        // Open MasteryDialog: 60611 closes, 60620 opens and arrow 60620 points at MasteryDialog.m_manufacturing.
        masteryOpen = world.MasteryIsOpen = true;
        guide.QueueOccurrence(GuideOccurrence.Dialog, 0);
        // Advance summary opening animation so 60611 reaches state 2 and checks close
        for (int i = 0; i < 30 && !guide.IsCleared(60611); i++) Step(1);
        Assert.That(guide.IsCleared(60611), Is.True, "60611 clears when MasteryDialog opens");
        Step(2);
        Assert.That(guide.FindEntity(60620).State, Is.EqualTo(2), "60620 opens after 60611 clears");
        Assert.That(pane.ArrowPosition(60620), Is.Not.Null, "arrow 60620 points at MasteryDialog.m_manufacturing");

        // Select Production main tab (index 1) and wait out the 1000 ms timeout -> 60620 clears and 60630 opens.
        var mainTab = masteryHost.Child("m_mainTab");
        Assert.That(mainTab, Is.Not.Null);
        masteryHost.Invoke(mainTab, "setSelectedButtonByIndex", 1);
        masteryHost.Player.Tick();
        Assert.That(mastery.MainTabIndex(), Is.EqualTo(1));
        for (int i = 0; i < 10 && !guide.IsCleared(60620); i++) Step(1);
        Assert.That(guide.IsCleared(60620), Is.True, "60620 clears on MasteryMainTabIndex=1 + 1000ms");
        Step(2);
        Assert.That(guide.FindEntity(60630).State, Is.GreaterThanOrEqualTo(1), "60630 (Hero Ring craft summary) opens");

        // Craft Hero Ring -> quest 90000590 becomes satisfied -> 60630 clears and 60640 opens.
        world.QuestSatisfied = true;
        for (int i = 0; i < 30 && !guide.IsCleared(60630); i++) Step(1);
        Assert.That(guide.IsCleared(60630), Is.True, "60630 clears when quest 90000590 is satisfied");
        Step(2);
        Assert.That(guide.FindEntity(60640).State, Is.GreaterThanOrEqualTo(1), "60640 opens when quest 90000590 is satisfied");
    }

    [Test]
    [GameData]
    public void EveryMapleGuideArrowTargetResolvesToRealUiElement()
    {
        var (packs, src, tables, model) = Env();
        var guideTable = GuideTable.Load(packs);
        var mgFiles = guideTable.Files.Where(f => f.Path.Contains("mapleguide", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.That(mgFiles, Is.Not.Empty, "table/guide_mapleguide.xml present");

        // Build real controllers + hosts for every dialog referenced by table/guide_MapleGuide.xml
        var menu = new GameMenuController { Table = GameMenuTable.Load(packs, model.IsFeatureEnabled), EnabledBy = _ => true, FilterPasses = _ => true };
        var menuHost = LoadMovie(src, menu, model);
        var invCtrl = new InventoryController();
        var invHost = LoadMovie(src, invCtrl, model);
        var mastery = new MasteryController { Table = tables.MasteryRecipes };
        var masteryHost = LoadMovie(src, mastery, model);
        var playInst = new PlayInstrumentDialogController();
        var playInstHost = LoadMovie(src, playInst, model);
        var cubeCtx = new CubePaletteContext
        {
            Tables = tables,
            Stock = new FurnishingStock(),
            HasPc = () => true,
            // FUN_140930c50: true only when acting as a delegated builder in another player's house;
            // Maple Guide events 61311 / 61101 gate on IsMyHome (own home => false).
            InOwnersHouse = () => false,
            PcVip = () => 0,
            PlotMode = () => 0,
            Field = () => new FieldData { Id = 62000000, IndoorMask = 3 },
            CraftMode = () => 1,
            PlacedById = _ => 0,
            PlacedByIdAndOwner = (_, _) => 0,
            PlacedByUid = _ => 0,
        };
        var cubePalette = new UgcCubePaletteDialogController { Ctx = cubeCtx };
        var cubePaletteHost = LoadMovie(src, cubePalette, model);

        var loaded = new Dictionary<string, (UiController C, UiHost H)>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConstructHelpDialog"] = (new ConstructHelpDialogController(), null),
            ["GameMenuDialog"] = (menu, menuHost),
            ["HomeInfoDialog"] = (new HomeInfoDialogController(null), null),
            ["HomeMenuDialog"] = (new HomeMenuDialogController(null), null),
            ["InventoryDialog"] = (invCtrl, invHost),
            ["MasteryDialog"] = (mastery, masteryHost),
            ["PetSystemDialog"] = (new PetSystemDialogController(), null),
            ["PlayInstrumentDialog"] = (playInst, playInstHost),
            ["UGCCameraDialog"] = (new UgcCameraDialogController(), null),
            ["UGCCubePaletteDialog"] = (cubePalette, cubePaletteHost),
            ["UGCHousingPointDialog"] = (new HousingPointDialogController(), null),
            ["UGCItemEditDialog"] = (new UgcItemEditDialogController(null), null),
            ["UpperHudDialog"] = (new UpperHudController(), null),
        };
        foreach (var k in loaded.Keys.ToList())
        {
            var (c, h) = loaded[k];
            if (h == null) loaded[k] = (c, LoadMovie(src, c, model));
        }

        string activeTopDialog = null;
        GuideInventory fakeInv = new() { Items = Array.Empty<GuideInventoryItem>(), ScrollPage = 0 };
        var pane = new GuideEventController
        {
            Strings = GuideStrings.Shared(packs, "en"),
            DialogOfName = n => n != null && loaded.TryGetValue(n, out var x) ? GuideControllerDialog.Of(x.C) : null,
            DialogOfId = id => id == 0x4e2d ? GuideControllerDialog.Of(invCtrl) : null,
            TopDialogName = () => activeTopDialog,
            GameMenuChildPos = (el, clip) => GameMenuController.MenuChildPos(menu.Table, el, clip),
            InventoryOf = () => fakeInv,
            InventoryTabOf = tabName =>
            {
                int idx = -1;
                for (int i = 0; i < invCtrl.Tabs.Count; i++)
                    if (string.Equals(invCtrl.Tabs[i].Name, tabName, StringComparison.Ordinal)) { idx = i; break; }
                if (idx < 0) return null;
                var bar = invHost.Child("m_tab");
                if (bar == null) return null;
                var btn = invHost.Invoke(bar, "getButtonAt", idx);
                if (Rt.IsNullish(btn)) return null;
                return (Rt.ToNumber(invHost.Get(bar, "x")), Rt.ToNumber(invHost.Get(bar, "y")),
                    Rt.ToNumber(invHost.Get(btn, "x")), Rt.ToNumber(invHost.Get(btn, "y")));
            },
            CubeTypeRowPos = typeId => cubePalette.GetCubeTypeRowPosition(typeId),
            ProjectWorld = _ => (640d, 360d),
        };
        var paneHost = LoadMovie(src, pane, model);

        int total = 0, passed = 0, clientHomeMenuCollision = 0, worldArrows = 0;
        var failures = new List<string>();
        int nextId = 100000;

        foreach (var f in mgFiles)
        foreach (var ev in f.Events.Trees())
        {
            int evId = int.Parse((string)ev.Attribute("id")!);
            foreach (var a in ev.Descendants("action"))
            {
                string type = (string)a.Attribute("type") ?? "";
                if (type.Equals("uiArrow", StringComparison.OrdinalIgnoreCase))
                {
                    total++;
                    worldArrows++;
                    var act = (UiArrowAction)GuideAction.Create(a);
                    int aid = nextId++;
                    pane.AddArrow(new GuideArrow(aid, act.Offset, act.Direction, act.Align, act.TextId));
                    pane.Process();
                    if (pane.ArrowPosition(aid) != null) passed++;
                    else failures.Add($"ev={evId} uiArrow failed to project");
                    pane.ReleaseArrow(aid);
                    continue;
                }
                if (!type.Equals("uiArrowDialog", StringComparison.OrdinalIgnoreCase)) continue;
                total++;
                var dAct = (UiArrowDialogAction)GuideAction.Create(a);
                activeTopDialog = dAct.FocusDialogNames.Count > 0 ? dAct.FocusDialogNames[0] : null;

                // Client-identical RegisterObject collision: UIPhotoStudioMenuDialog overwrites UIHomeMenuDialog
                // under "HomeMenuDialog" (DialogGates.cs:29-34); verify the movie still has the control itself.
                if (dAct.DialogName.Equals("HomeMenuDialog", StringComparison.OrdinalIgnoreCase))
                {
                    clientHomeMenuCollision++;
                }

                // Prepare dynamic dialog state matching the guide event's open conditions
                if (dAct.DialogName.Equals("GameMenuDialog", StringComparison.OrdinalIgnoreCase)
                    && dAct.ChildName.Count >= 2 && dAct.ChildName[0] == "m_menus")
                {
                    var def = menu.Table.FindByName(dAct.ChildName[1]);
                    if (def != null && menu.Table.IsChild(def.Id))
                    {
                        string top = menu.Table.Find(menu.Table.FindTopId(def.Id))?.Name;
                        if (top != null) HoverGameMenuGroup(menuHost, top);
                    }
                }
                else if (dAct.DialogName.Equals("PlayInstrumentDialog", StringComparison.OrdinalIgnoreCase)
                    && dAct.ChildName.Count > 0 && dAct.ChildName[0] == "m_playScorePage")
                {
                    // Event 60314 gates on PlayInstrumentTabIndex=1 (Play Score tab)
                    playInstHost.Invoke(playInstHost.Entity, "onSelectTab", 1);
                    for (int i = 0; i < 5; i++) playInstHost.Player.Tick();
                }
                else if (dAct.CustomPosType.Equals("inventoryItemID", StringComparison.OrdinalIgnoreCase))
                {
                    var itemData = tables.Items.Get(dAct.CustomPosValue);
                    if (itemData == null)
                    {
                        failures.Add($"ev={evId} inventoryItemID={dAct.CustomPosValue} not in ItemDataTable");
                        continue;
                    }
                    fakeInv = new GuideInventory
                    {
                        ScrollPage = 0,
                        Items = new[] { new GuideInventoryItem(0, dAct.CustomPosValue, itemData.Type, itemData.IconCode, itemData.HasCubeTextureMesh, false, true) },
                    };
                }
                else if (dAct.CustomPosType.Equals("inventoryIconType", StringComparison.OrdinalIgnoreCase))
                {
                    fakeInv = new GuideInventory
                    {
                        ScrollPage = 0,
                        Items = new[] { new GuideInventoryItem(0, 1, 0, dAct.CustomPosValue, false, false, true) },
                    };
                }

                int id = nextId++;
                pane.AddArrow(new GuideDialogArrow(id, dAct.Offset, dAct.Direction, dAct.Align, dAct.TextId,
                    dAct.DialogId, dAct.DialogName, dAct.ChildIndex, dAct.ChildName, dAct.FocusDialogNames,
                    dAct.CustomPosType, dAct.CustomPosValue));
                pane.Process();
                var pos = pane.ArrowPosition(id);
                pane.ReleaseArrow(id);

                if (pos != null && !double.IsNaN(pos.Value.X) && !double.IsNaN(pos.Value.Y)) passed++;
                else failures.Add($"ev={evId} dlg={dAct.DialogName} custom={dAct.CustomPosType}({dAct.CustomPosValue}) child={string.Join(".", dAct.ChildName)} idx={dAct.ChildIndex}");
            }
        }

        TestContext.WriteLine($"MapleGuide arrow census ({DataSets.Var}): total={total} (world={worldArrows}, dialog={total - worldArrows}), resolved={passed}, fail={failures.Count}, clientHomeMenuCollision={clientHomeMenuCollision}");
        Assert.That(total, Is.GreaterThan(0));
        Assert.That(failures, Is.Empty, "unresolved Maple Guide arrow targets:\n" + string.Join("\n", failures));
    }

    [Test]
    [GameData]
    public void GuideArrowPerFramePushAllocatesZeroBytes()
    {
        var (packs, src, tables, model) = Env();
        var menu = new GameMenuController { Table = GameMenuTable.Load(packs, model.IsFeatureEnabled), EnabledBy = _ => true, FilterPasses = _ => true };
        var menuHost = LoadMovie(src, menu, model);
        var mastery = new MasteryController { Table = tables.MasteryRecipes };
        LoadMovie(src, mastery, model);

        var pane = new GuideEventController
        {
            Strings = GuideStrings.Shared(packs, "en"),
            DialogOfName = n => string.Equals(n, "GameMenuDialog", StringComparison.OrdinalIgnoreCase)
                ? GuideControllerDialog.Of(menu)
                : string.Equals(n, "MasteryDialog", StringComparison.OrdinalIgnoreCase)
                    ? GuideControllerDialog.Of(mastery) : null,
            TopDialogName = () => "MasteryDialog",
            GameMenuChildPos = (el, clip) => GameMenuController.MenuChildPos(menu.Table, el, clip),
            NowMs = () => 1000u,
        };
        var paneHost = LoadMovie(src, pane, model);

        // Add Handicraft step arrows 60610 (GameMenuDialog.m_menus.gamegroup) and 60620 (MasteryDialog.m_manufacturing)
        pane.AddArrow(new GuideDialogArrow(60610, new(-20, 0, 0), 2, 1, 60610, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "gamegroup" }, Array.Empty<string>(), "", 0));
        pane.AddArrow(new GuideDialogArrow(60620, Vector3.Zero, 2, 1, 60620, 0, "MasteryDialog", -1,
            new[] { "m_manufacturing" }, new[] { "MasteryDialog" }, "", 0));

        // Warm up: first frames build the movie clips, cache OffX/OffY/Clip/Tip, and settle balloon flip/clamp
        for (int i = 0; i < 10; i++)
        {
            paneHost.Player.Tick();
            pane.Process();
        }
        Assert.That(pane.ArrowPosition(60610), Is.Not.Null);
        Assert.That(pane.ArrowPosition(60620), Is.Not.Null);

        // Verify fast display-object / CLIK _width reads match AS3 Get("width") on both targets
        var gmTarget = (GuideObjectNode)GuideControllerDialog.Of(menu).Root.Child("m_menus").Child("gamegroup");
        var msTarget = (GuideObjectNode)GuideControllerDialog.Of(mastery).Root.Child("m_manufacturing");
        Assert.That(gmTarget.WidthCeil, Is.EqualTo(Math.Ceiling(Rt.ToNumber(gmTarget.Host.Get(gmTarget.Target, "width")))));
        Assert.That(msTarget.WidthCeil, Is.EqualTo(Math.Ceiling(Rt.ToNumber(msTarget.Host.Get(msTarget.Target, "width")))));

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 60; i++) pane.Process();
        });
        TestContext.WriteLine($"GuideEventController.Process x60 ({DataSets.Var}): {bytes} B");
        Assert.That(bytes, Is.EqualTo(0), "steady-state guide arrow push + balloon layout must allocate 0 B per frame");
    }

    [Test]
    [GameData]
    public void GuideObjectNodeWidthCeilMatchesAsTextFieldWidth()
    {
        var (packs, src, _, model) = Env();
        var pane = new GuideEventController { Strings = GuideStrings.Shared(packs, "en") };
        var host = LoadMovie(src, pane, model);

        var tf = (AsTextField)host.RT.GetClass("flash.text.TextField").Construct();
        tf.width = 120.4;
        tf.height = 40;
        tf.rotation = 45;

        double as3Width = Math.Ceiling(Rt.ToNumber(host.Get(tf, "width")));
        double baseWidth = Math.Ceiling(((AsDisplayObject)tf).width);
        Assert.That(as3Width, Is.Not.EqualTo(baseWidth), "rotated AsTextField must differentiate AsTextField.width from AsDisplayObject.width");

        var node = new GuideObjectNode(host, tf);
        Assert.That(node.WidthCeil, Is.EqualTo(as3Width), "GuideObjectNode.WidthCeil must read AsTextField.width");
    }

    [Test]
    public void ItemBookAddRaisesAddedOnlyAndMutationsRaiseUpdated()
    {
        var book = new ItemBook();
        int added = 0, removed = 0, updated = 0;
        book.Added += _ => added++;
        book.Removed += (_, _) => removed++;
        book.Updated += _ => updated++;

        var item = new EquipItem { Uid = 100, Id = 33000004, Amount = 10, InventorySlot = 0 };
        book.Apply(new ItemMessage.Add(item));
        Assert.That((added, removed, updated), Is.EqualTo((1, 0, 0)), "Add must raise Added only, not Updated");

        book.Apply(new ItemMessage.Amount(100, 9));
        Assert.That((added, removed, updated), Is.EqualTo((1, 0, 1)), "Amount must raise Updated");

        book.Apply(new ItemMessage.Move(100, 1, 0, 0));
        Assert.That((added, removed, updated), Is.EqualTo((1, 0, 2)), "Move must raise Updated");

        book.Apply(new ItemMessage.Update(100, new EquipItem { Uid = 100, Id = 33000004, Amount = 8, InventorySlot = 1 }));
        Assert.That((added, removed, updated), Is.EqualTo((1, 0, 3)), "Update must raise Updated");

        book.Apply(new ItemMessage.NotifyNew(100, 1, "Hero"));
        Assert.That((added, removed, updated), Is.EqualTo((1, 0, 4)), "NotifyNew must raise Updated");

        book.Apply(new ItemMessage.Remove(100));
        Assert.That((added, removed, updated), Is.EqualTo((1, 1, 4)), "Remove must raise Removed only, not Updated");
    }

    [Test]
    public void LiveGuideItemValidityAndListenersMatchClient()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "game", "net", "LiveSession.Guide.cs"));
        Assert.That(src, Does.Contain("InstrumentManager.IsValidRecord"), "GuideItemValid must use InstrumentManager.IsValidRecord for pet/maid/score rules");
        Assert.That(src, Does.Contain("Items.Updated +="), "WireGuideItemListeners must subscribe Items.Updated");
        Assert.That(src, Does.Not.Contain("Items.Changed +="), "WireGuideItemListeners must not double-fire on Add via Items.Changed");

        // Pet / maid expired items stay valid; depleted non-empty music scores are invalid (CItem::FUN_140528980)
        var expiredPet = new EquipItem { Uid = 1, Id = 60000001, ExpiryTime = 100 };
        var petData = new Ms2.Ui.Items.ItemData { Id = 60000001, Type = 0xb };
        Assert.That(InstrumentManager.IsValidRecord(expiredPet, petData, 200), Is.True);

        var expiredMaid = new EquipItem { Uid = 4, Id = 50500001, ExpiryTime = 100 };
        var maidData = new Ms2.Ui.Items.ItemData { Id = 50500001, Type = 6, Subtype = 7, Param2 = 1 };
        Assert.That(InstrumentManager.IsValidRecord(expiredMaid, maidData, 200), Is.True);

        var expiredNormal = new EquipItem { Uid = 2, Id = 33000004, ExpiryTime = 100 };
        var normalData = new Ms2.Ui.Items.ItemData { Id = 33000004 };
        Assert.That(InstrumentManager.IsValidRecord(expiredNormal, normalData, 200), Is.False);

        var depletedScore = new EquipItem { Uid = 3, Id = 35000001, RemainUses = 0, HasMusic = true, MusicWriter = "Bard" };
        var scoreData = new Ms2.Ui.Items.ItemData { Id = 35000001, Type = 0xc };
        Assert.That(InstrumentManager.IsValidRecord(depletedScore, scoreData, 200), Is.False);
    }
}
