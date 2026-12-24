using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Gathering success-rate text synchronization (g_143ab3150, CMasteryTable::LimitState @0x14066bc40,
/// UIMasteryObjectMark::UpdateRecipeMarkTexts @0x140e5b720, CFunctionCubeService::FUN_14122f270 case 9
/// functioncubeobject.cpp:2517-2518, CInteractGatheringObject::vfunc_2 interactobject.cpp:1475-1476,
/// CSmartPushAutoInteraction::vfunc_4 smartpush.cpp:1104-1105, CSceneStateGame::OnUserEnv mode 8
/// scenestategame.cpp:4469-4478) across homemade cubes, field gathering nodes, SmartPush auto-interaction,
/// and UIMasteryDialog on both data sets.
/// </summary>
[DataFixture]
public class GatherRateSyncTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static InteractObjectTable interactTable { get => interactBySet.Value; set => interactBySet.Value = value; }
    static readonly PerDataSet<InteractObjectTable> interactBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
            interactTable = InteractObjectTable.Shared(packs);
        }
        return tables;
    }

    static string FindPropText(object obj)
    {
        if (obj is AsTextField tf && tf.name == "prop") return tf.Text;
        if (obj is AsContainer doc)
            for (int i = 0; i < doc.Children.Count; i++)
                if (FindPropText(doc.Children[i]) is { } s) return s;
        return null;
    }

    static string MarkProp(GameTables t, int limit) => t.Common(limit switch
    {
        0 => "s_mastery_mark_success_prop_high",
        1 => "s_mastery_mark_success_prop_normal",
        2 => "s_mastery_mark_success_prop_low",
        _ => "s_mastery_mark_success_prop_zero",
    }) ?? "";

    sealed class StubInteractHost : IInteractHost
    {
        public bool AutoGatherBadge;
        public bool ShowEffect = true;
        public MasteryRecipeTable Recipes;
        public bool HasAutoGatherBadge => AutoGatherBadge;
        public bool CanShowGatheringEffect(int recipeId) => ShowEffect;
        public int GatheringLimitState(int recipeId, IReadOnlyDictionary<int, int> gathered) =>
            Recipes != null ? Recipes.LimitState(recipeId, gathered) : 0;
        public bool HasPlayer => true;
        public bool IsRestricted(int kind) => false;
        public int FieldId => 2000001;
        public ushort Channel => 1;
        public long NowMs => 1000;
        public int PlayerStateId => 1;
        public bool PlayerRiding => false;
        public bool RideOffForInteract(int rowId, string name) => false;
        public int LocalObjectId => 1;
        public bool ItemExists(int itemId) => true;
        public bool IsInteractObjectShutdown(int fieldId, int rowId) => false;
        public void FlushPlayerState() { }
        public float MasteryInteractionDistance => 150f;
        public QuestMaskTable.QuestStatus QuestStatusOf(int questId) => default;
        public bool HasRequiredItem(uint code, int rank, uint consume) => true;
        public bool HasAdditionalEffect(uint effectId, ushort level) => false;
        public string AdditionalEffectName(uint effectId, ushort level) => "";
        public bool IsPartyLeader => false;
        public int MasteryGrade(int masteryType) => 1;
        public bool HasHomeInteractPrivilege(int rowId) => false;
        public int OwnPvpPoint => 0;
        public bool CanGatherRecipe(int recipeId) => true;
        public void Send(Ms2.Net.Wire.IOutPacket packet) { }
        public string Common(int id) => "";
        public string CommonByKey(string key) => "";
        public string ItemName(uint itemCode) => "";
        public string InteractActionName(int rowId) => "";
        public string InteractNoticeText(int nameId) => "";
        public string MasteryTypeName(int type) => "";
        public string MasteryGradeName(int type, int value) => "";
        public void SystemNotice(string text, int style = 1) { }
        public void ChatNotice(string text) { }
        public bool StartCasting(ICastingEventListener listener, string text, int durationMs) => false;
        public void CancelCasting() { }
        public void PlayPlayerAnim(string animName, bool loop) { }
        public void StopPlayerInteractAnim() { }
        public void OnObjectStateChanged(LiveInteractObject obj) { }
        public void OnObjectSuccessEffect(LiveInteractObject obj, string effectAsset) { }
        public int OnOpenUiDialog(string swf, string value) => 0;
        public void OnGuideTrigger(int triggerType, int rowId) { }
        public void StillOpen(string what) { }
    }

    [Test]
    [GameData]
    public void LocalPlayerPositionPopulatesMarkStatusAndDisablesExhaustedMarksEvenWhenUiModelFlagIsUnset()
    {
        // Regression for LiveMasteryMarks passing new UiModel(tables) (HasLocalPlayer == false):
        // UIMasteryObjectMark::UpdateRecipeMarkTexts (@0x140e5b720, uimasteryobjectmark.cpp:454-463) checks
        // WorldService::GetLocalPlayer() != 0 (PlayerPosition() != null), setting DifferentialName status and
        // nEnabled = (nFactor != 0 && nLimit != 3) ? 1 : 0.
        var t = Tables();
        var ricePaddy = t.MasteryRecipes.Find(60000011) ?? t.MasteryRecipes.Recipes(6).First();
        var mastery = new MasteryData();
        mastery.Exp[ricePaddy.Type] = ricePaddy.RequireMastery;

        var c = new MasteryObjectMarkController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            PlayerPosition = () => (0, 0, 0),
            ProjectCube = _ => new MasteryObjectMarkController.Screen(100, 200, 0),
            LocalAccountId = () => 42,
            ItemName = id => t.ItemName(id) ?? "",
            Gathered = () => mastery.Gathering,
        };
        var cube = new MasteryObjectMarkController.Cube { Id = "4_1", ItemId = 50400191, RecipeId = ricePaddy.Id, X = 10, Y = 0, Z = 0, OwnerAccountId = 42 };
        c.FindCube = id => id == cube.Id ? cube : null;

        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, new UiModel(t)); // HasLocalPlayer intentionally false
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();

        c.AddCubeMark(cube);
        c.Process();
        p.Tick();

        var m = c.Cubes[cube.Id];
        int factor = t.MasteryRecipes.Factor(ricePaddy.Id, ricePaddy.RequireMastery);
        string expectedStatus = factor == 0 ? "disable" : t.MasteryRecipes.DifferentialName(ricePaddy.Id, ricePaddy.RequireMastery);
        Assert.That(m.Status, Is.EqualTo(expectedStatus), "differential status must be set when local player exists");
        Assert.That(m.Enabled, Is.EqualTo(factor != 0 ? 1 : 0));

        // Exhaust the recipe to LimitState == 3 (Impossible): Enabled must drop to 0 so the mark hides when walking away.
        int maxCount = MasteryRecipeTable.LuaGatheringMaxCount(ricePaddy.HighPropLimit, ricePaddy.NormalPropLimit);
        mastery.Gathering[ricePaddy.Id] = maxCount;
        c.Process();
        p.Tick();
        Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 3)));
        Assert.That(m.Enabled, Is.EqualTo(0), "nEnabled must be 0 when LimitState == 3 (uimasteryobjectmark.cpp:462)");

        // Walk out of tooltip distance while exhausted: clip must hide because Enabled == 0 and Shown == 0.
        c.PlayerPosition = () => (300, 0, 0);
        c.Process();
        p.Tick();
        Assert.That(m.Shown, Is.EqualTo(0));
        Assert.That(m.Visible, Is.False, "exhausted mark hides when player walks past TooltipDistance");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void RicePaddyMarkUpdatesPerHarvestThroughCoolingRespawnAndDailyReset()
    {
        var t = Tables();
        var rice = t.MasteryRecipes.Find(60000011);
        Assert.That(rice, Is.Not.Null, "Rice Paddy recipe 60000011 present");
        int high = (int)rice.HighPropLimit;
        int normal = (int)rice.NormalPropLimit;
        int max = MasteryRecipeTable.LuaGatheringMaxCount(rice.HighPropLimit, rice.NormalPropLimit);

        var mastery = new MasteryData();
        mastery.Exp[rice.Type] = rice.RequireMastery;
        // Login UserEnv mode 8 arrives with prior count (high - 2): still High before harvesting.
        mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int> { [rice.Id] = high - 2 }));

        var c = new MasteryObjectMarkController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            PlayerPosition = () => (0, 0, 0),
            ProjectCube = _ => new MasteryObjectMarkController.Screen(100, 200, 0),
            LocalAccountId = () => 42,
            ItemName = id => t.ItemName(id) ?? "",
            Gathered = () => mastery.Gathering,
        };
        var cube = new MasteryObjectMarkController.Cube { Id = "4_10", ItemId = 50400191, RecipeId = rice.Id, X = 10, Y = 0, Z = 0, OwnerAccountId = 42 };
        c.FindCube = id => id == cube.Id ? cube : null;

        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        p.Translate = k => k.TrimStart('$');
        var model = new UiModel(t) { HasLocalPlayer = true };
        model.Features.Add(0x59);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        c.AddCubeMark(cube);

        void StepHarvest(int expectedLimit)
        {
            // Server sends UpdateFunctionCube(state=1) + LifeSkillSuccess(count=1)
            cube.State = 1;
            mastery.AddGathering(rice.Id, 1);
            c.Process(); p.Tick();
            // Server respawns cube (state=0)
            cube.State = 0;
            c.Process(); p.Tick();
            var m = c.Cubes[cube.Id];
            Assert.That(m.Prop, Is.EqualTo(MarkProp(t, expectedLimit)), $"count={mastery.Gathering[rice.Id]}");
            Assert.That(m.Enabled, Is.EqualTo(expectedLimit == 3 ? 0 : 1));
            Assert.That(FindPropText(p.Stage), Is.Not.Null.And.Not.Empty);
        }

        c.Process(); p.Tick();
        string highText = FindPropText(p.Stage);
        Assert.That(c.Cubes[cube.Id].Prop, Is.EqualTo(MarkProp(t, 0)));

        // Harvest to high - 1 (still High), then to high (Average)
        StepHarvest(0);
        StepHarvest(1);
        string avgText = FindPropText(p.Stage);
        Assert.That(avgText, Is.Not.EqualTo(highText), "rendered tooltip text must change from High to Average");

        // Harvest up to normal (Low)
        while (mastery.Gathering[rice.Id] < normal - 1) StepHarvest(1);
        StepHarvest(2);
        string lowText = FindPropText(p.Stage);
        Assert.That(lowText, Is.Not.EqualTo(avgText), "rendered tooltip text must change from Average to Low");

        // Harvest up to max (Impossible)
        while (mastery.Gathering[rice.Id] < max - 1) StepHarvest(2);
        StepHarvest(3);
        string zeroText = FindPropText(p.Stage);
        Assert.That(zeroText, Is.Not.EqualTo(lowText), "rendered tooltip text must change from Low to Impossible");

        // Daily reset: UserEnv mode 8 with empty map restores High and Enabled=1
        mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()));
        c.Process(); p.Tick();
        Assert.That(c.Cubes[cube.Id].Prop, Is.EqualTo(MarkProp(t, 0)));
        Assert.That(c.Cubes[cube.Id].Enabled, Is.EqualTo(1));
        Assert.That(FindPropText(p.Stage), Is.EqualTo(highText), "daily reset restores rendered tooltip text to High");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void EveryProductionRecipeHomemadeCubeAndGatheringInteractObjectStepsThroughAllRatesAndDailyReset()
    {
        // Whole-list sweep over all 4 gathering/production mastery types (3 mining, 4 foraging, 5 breeding, 6 farming),
        // all homemade cubes (ControlType 7/8), and all kind-6 gathering interact objects with a known recipe.
        var t = Tables();
        var mastery = new MasteryData();
        var c = new MasteryObjectMarkController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            PlayerPosition = () => (0, 0, 0),
            Gathered = () => mastery.Gathering,
            ItemName = id => t.ItemName(id) ?? "",
            ObjectName = id => t.ReservedWords.Lookup("stringinteractobjectaction", id),
        };
        var (_, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        p.Translate = k => k.TrimStart('$');
        var model = new UiModel(t) { HasLocalPlayer = true };
        model.Features.Add(0x59);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);

        int recipesChecked = 0, finiteChecked = 0, cubesChecked = 0, interactChecked = 0;

        // 1. Every production recipe (types 3, 4, 5, 6)
        foreach (int type in new[] { 3, 4, 5, 6 })
        {
            foreach (var r in t.MasteryRecipes.Recipes(type))
            {
                recipesChecked++;
                mastery.Clear();
                mastery.Exp[r.Type] = r.RequireMastery;
                var m = new MasteryObjectMarkController.Mark();
                Assert.That(c.UpdateRecipeMarkTexts(r.Id, m), Is.True, $"recipe {r.Id} initial");
                Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 0)), $"recipe {r.Id} count 0 must be High");

                if (r.HighPropLimit >= 10000) continue; // sentinel unlimited recipes (e.g. 99999)
                finiteChecked++;
                int max = MasteryRecipeTable.LuaGatheringMaxCount(r.HighPropLimit, r.NormalPropLimit);

                // Count = HighPropLimit -> LimitState 1 (Average)
                mastery.AddGathering(r.Id, (int)r.HighPropLimit);
                Assert.That(c.UpdateRecipeMarkTexts(r.Id, m), Is.True, $"recipe {r.Id} -> Average");
                Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 1)), $"recipe {r.Id} at high limit");

                // Count = NormalPropLimit -> LimitState 2 (Low)
                mastery.AddGathering(r.Id, (int)(r.NormalPropLimit - r.HighPropLimit));
                Assert.That(c.UpdateRecipeMarkTexts(r.Id, m), Is.True, $"recipe {r.Id} -> Low");
                Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 2)), $"recipe {r.Id} at normal limit");

                // Count = Max -> LimitState 3 (Impossible) and Enabled = 0
                mastery.AddGathering(r.Id, max - (int)r.NormalPropLimit);
                Assert.That(c.UpdateRecipeMarkTexts(r.Id, m), Is.True, $"recipe {r.Id} -> Impossible");
                Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 3)), $"recipe {r.Id} at max count");
                Assert.That(m.Enabled, Is.EqualTo(0), $"recipe {r.Id} disabled at max count");

                // Daily reset (UserEnv mode 8 empty) -> back to High
                mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()));
                Assert.That(c.UpdateRecipeMarkTexts(r.Id, m), Is.True, $"recipe {r.Id} -> reset High");
                Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 0)), $"recipe {r.Id} after daily reset");
            }
        }

        // 2. Every homemade breeding (7) and farming (8) cube item
        for (int itemId = 50400000; itemId <= 50400350; itemId++)
        {
            var item = t.Items.Get(itemId);
            if (item == null || item.InstallObjCode == 0) continue;
            var cubeData = t.ObjectDataOf(item.InstallObjCode)?.Cube;
            if (cubeData is not { Enabled: true, ControlType: 7 or 8 }) continue;
            var r = t.MasteryRecipes.Find(cubeData.RecipeId);
            Assert.That(r, Is.Not.Null, $"homemade item {itemId} recipe {cubeData.RecipeId} must exist");
            cubesChecked++;

            mastery.Clear();
            mastery.Exp[r.Type] = r.RequireMastery;
            var cube = new MasteryObjectMarkController.Cube { Id = $"4_{itemId}", ItemId = itemId, RecipeId = r.Id };
            var m = new MasteryObjectMarkController.Mark();
            c.UpdateCubeMarkTexts(cube, m);
            Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 0)), $"cube {itemId} initial High");
            Assert.That(m.Type, Is.EqualTo(cubeData.ControlType == 7 ? "breeding" : "farming"));

            int max = MasteryRecipeTable.LuaGatheringMaxCount(r.HighPropLimit, r.NormalPropLimit);
            mastery.AddGathering(r.Id, max);
            c.UpdateCubeMarkTexts(cube, m);
            Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 3)), $"cube {itemId} exhausted");
            Assert.That(m.Enabled, Is.EqualTo(0));

            mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()));
            c.UpdateCubeMarkTexts(cube, m);
            Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 0)), $"cube {itemId} reset High");
        }

        // 3. Every InteractObject kind=6 row whose recipe exists in MasteryRecipes
        foreach (var row in interactTable.Rows)
        {
            if (row.Type != InteractObjectMessage.KindGathering) continue;
            var r = t.MasteryRecipes.Find(row.GatheringRecipeId);
            if (r == null) continue;
            interactChecked++;

            mastery.Clear();
            mastery.Exp[r.Type] = r.RequireMastery;
            var node = new MasteryObjectMarkController.Node { Name = $"n_{row.Id}", RowId = row.Id, RecipeId = r.Id };
            var m = new MasteryObjectMarkController.Mark();
            c.UpdateNodeMarkTexts(node, m);
            Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 0)), $"interact {row.Id} initial High");
            if (r.HighPropLimit < 10000)
            {
                int max = MasteryRecipeTable.LuaGatheringMaxCount(r.HighPropLimit, r.NormalPropLimit);
                mastery.AddGathering(r.Id, max);
                c.UpdateNodeMarkTexts(node, m);
                Assert.That(m.Prop, Is.EqualTo(MarkProp(t, 3)), $"interact {row.Id} exhausted");
                Assert.That(m.Enabled, Is.EqualTo(0));
            }
        }

        Assert.That(recipesChecked, Is.GreaterThanOrEqualTo(60));
        Assert.That(finiteChecked, Is.GreaterThanOrEqualTo(50));
        Assert.That(cubesChecked, Is.GreaterThanOrEqualTo(30));
        Assert.That(interactChecked, Is.GreaterThan(1000));
    }

    [Test]
    [GameData]
    public void FieldGatherInteractObjectAndSmartPushShareSingleSessionMapAcrossFieldTransitionsAndResets()
    {
        var t = Tables();
        var miningRow = interactTable.Rows.First(r => r.Type == InteractObjectMessage.KindGathering && t.MasteryRecipes.Find(r.GatheringRecipeId) is { Type: 3, HighPropLimit: < 10000 });
        var recipe = t.MasteryRecipes.Find(miningRow.GatheringRecipeId)!;
        var mastery = new MasteryData();

        // Login UserEnv mode 8 sets prior count = 3
        mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int> { [recipe.Id] = 3 }));

        static FieldEntity MakeGatherEntity(string id, int rowId)
        {
            var raw = new XEntity { Id = id, ModelName = "MS2InteractObject", Name = "obj_" + id };
            raw.Props["interactID"] = rowId.ToString();
            raw.Props["Position"] = "0, 0, 0";
            raw.Props["Rotation"] = "0, 0, 0";
            var flat = new FlatModel { Name = "MS2InteractMesh" };
            flat.Mixins.Add("MS2InteractObject");
            return new FieldEntity { Raw = raw, Flat = flat };
        }

        // Field 1: LiveInteractObjects shares Mastery.Gathering directly (no duplicate count on RecipeGathered)
        var notifiedField = new List<(int RecipeId, int Count)>();
        var host1 = new StubInteractHost { AutoGatherBadge = true, Recipes = t.MasteryRecipes };
        var field1 = new LiveInteractObjects(host1, interactTable, sharedGatherCounts: mastery.Gathering)
        {
            RecipeGathered = (rid, cnt) => notifiedField.Add((rid, cnt)),
        };
        Assert.That(ReferenceEquals(field1.GatherCounts, mastery.Gathering), Is.True, "LiveInteractObjects must share Mastery.Gathering");
        field1.Attach(new[] { MakeGatherEntity("ore_1", miningRow.Id) });
        // Failed gather (GatherType != 0) must not increment or fire RecipeGathered
        field1.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore_1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 1 });
        Assert.That(mastery.Gathering[recipe.Id], Is.EqualTo(3), "failed gather must not increment count");
        Assert.That(notifiedField, Is.Empty);

        // Successful gather adds 2 -> total 5 (counted once, never doubled by RecipeGathered)
        field1.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore_1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 2 });
        Assert.That(mastery.Gathering[recipe.Id], Is.EqualTo(5), "shared gather count must increment exactly once");
        Assert.That(notifiedField, Is.EqualTo(new[] { (recipe.Id, 2) }));
        Assert.That(field1.CanUseAutoGatherObject(), Is.True, "auto-gather badge loop stays enabled below LimitState 3");

        // Field transition creates a new LiveInteractObjects on the same Mastery.Gathering; count must persist!
        var host2 = new StubInteractHost { AutoGatherBadge = true, Recipes = t.MasteryRecipes };
        var field2 = new LiveInteractObjects(host2, interactTable, sharedGatherCounts: mastery.Gathering)
        {
            RecipeGathered = (rid, cnt) => notifiedField.Add((rid, cnt)),
        };
        Assert.That(ReferenceEquals(field2.GatherCounts, mastery.Gathering), Is.True);
        field2.Attach(new[] { MakeGatherEntity("ore_2", miningRow.Id) });
        field2.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore_2", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That(mastery.Gathering[recipe.Id], Is.EqualTo(6), "count must persist across field transitions without doubling");

        // SmartPush auto-interaction shares the same Mastery.Gathering dictionary (counted once, never doubled by GatherAdded)
        var autoPush = t.SmartPush.All.First(d => d.Content is "AutoMining" or "AutoGathering" or "AutoFarming" or "AutoBreeding");
        int notifiedRecipe = 0, notifiedCount = 0;
        var notices = new SmartPushNotices(t.SmartPush, k => t.Common(k) ?? "", (_, _) => "", sharedGatherCounts: mastery.Gathering)
        {
            RecipeOf = _ => recipe.Id,
            RecipeName = _ => "ore",
            GatherAdded = (rid, cnt) => { notifiedRecipe = rid; notifiedCount = cnt; },
        };
        Assert.That(ReferenceEquals(notices.GatherCounts, mastery.Gathering), Is.True);
        notices.OnPositional(autoPush.Id, 2);
        Assert.That(mastery.Gathering[recipe.Id], Is.EqualTo(8), "SmartPush auto-interaction updates shared Mastery.Gathering once");
        Assert.That((notifiedRecipe, notifiedCount), Is.EqualTo((recipe.Id, 2)));

        // Exhaust via unified store -> auto-gather badge loop sees LimitState == 3 and stops
        int maxCount = MasteryRecipeTable.LuaGatheringMaxCount(recipe.HighPropLimit, recipe.NormalPropLimit);
        mastery.AddGathering(recipe.Id, maxCount - 8);
        Assert.That(mastery.Gathering[recipe.Id], Is.EqualTo(maxCount));
        Assert.That(field2.CanUseAutoGatherObject(), Is.False, "auto-gather badge loop stops when unified store reaches LimitState 3");

        // Daily reset (UserEnv mode 8) clears the single shared map for all readers (marks, dialog, SmartPush, badge loop)
        mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()));
        Assert.That(mastery.Gathering, Is.Empty);
        Assert.That(notices.GatherCounts, Is.Empty);
        Assert.That(field2.GatherCounts, Is.Empty);
        Assert.That(field2.CanUseAutoGatherObject(), Is.True, "daily reset re-enables auto-gather badge loop via unified store");

        // Session reset clears the shared map
        mastery.AddGathering(recipe.Id, 4);
        Assert.That(mastery.Gathering[recipe.Id], Is.EqualTo(4));
        mastery.Clear();
        Assert.That(mastery.Gathering, Is.Empty);
    }

    [Test]
    [GameData]
    public void MasteryDialogRefreshesProductionSubTabOnDailyResetAndHarvest()
    {
        var t = Tables();
        var rice = t.MasteryRecipes.Find(60000011) ?? t.MasteryRecipes.Recipes(6).First();
        var mastery = new MasteryData();
        mastery.Exp[rice.Type] = rice.RequireMastery;

        var c = new MasteryController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            World = () => new UiModel(t) { HasLocalPlayer = true },
            HomeField = () => true,
            MyHome = () => true,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var model = new UiModel(t) { HasLocalPlayer = true };
        model.Features.Add(0x59);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();

        // Select main tab 0 (production), then Farming sub-tab (slot 3 -> type 6)
        Assert.That(MasteryController.TypeForSlot(3), Is.EqualTo(6));
        host.Invoke(host.Child("m_mainTab"), "setSelectedButtonByIndex", 0);
        c.OnCallback("onSelectCategory", new object[] { 0 });
        host.Set(host.Child("m_subTab"), "selectedIndex", 3);
        c.OnCallback("onSelectMastery", new object[] { 3 });
        p.Tick();

        string FirstRowState()
        {
            var dp = host.Get(host.Child("m_objectList"), "dataProvider");
            var row = host.Invoke(dp, "requestItemAt", 0);
            return Rt.ToString(host.Get(row, "state"));
        }

        string initialState = FirstRowState();
        Assert.That(initialState, Does.Contain(t.Common("s_mastery_success_prop_high") is { } hs ? Ms2.Quest.ClientFormat.Format(hs, MasteryRecipeTable.TypeName(rice.Type, k => t.Common(k) ?? "")) : ""));

        // Exhaust Rice Paddy and trigger SetPendingSub (as OnHomemadeResult does)
        int max = MasteryRecipeTable.LuaGatheringMaxCount(rice.HighPropLimit, rice.NormalPropLimit);
        mastery.AddGathering(rice.Id, max);
        Assert.That(t.MasteryRecipes.LimitState(rice.Id, mastery.Gathering), Is.EqualTo(3));
        c.SetPendingSub(rice.Type);
        c.Process(1000);
        p.Tick();
        string zeroState = FirstRowState();
        Assert.That(zeroState, Is.Not.EqualTo(initialState), "exhausted harvest must update open MasteryDialog list");

        // Daily reset clears Mastery.Gathering and RefreshProductionSub queues refresh while open on production tab
        mastery.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()));
        Assert.That(t.MasteryRecipes.LimitState(rice.Id, mastery.Gathering), Is.EqualTo(0));
        c.RefreshProductionSub();
        c.Process(2000);
        p.Tick();
        Assert.That(FirstRowState(), Is.EqualTo(initialState), "daily reset RefreshProductionSub must restore MasteryDialog list text");
        Assert.That(rt.Errors.Where(e => !e.Contains("setRendererData")), Is.Empty);
    }

    [Test]
    public void AddGatheringIgnoresZeroRecipeOrNonPositiveCount()
    {
        var m = new MasteryData();
        m.AddGathering(0, 1);
        m.AddGathering(60000011, 0);
        m.AddGathering(60000011, -3);
        Assert.That(m.Gathering, Is.Empty);
        m.AddGathering(60000011, 1);
        m.AddGathering(60000011, 2);
        Assert.That(m.Gathering[60000011], Is.EqualTo(3));
    }

    [Test]
    [GameData]
    public void EveryAutoInteractionRowCarriesItsMasteryKindInActionValue()
    {
        // RecipeOf is keyed on m_nActionValue (vfunc_14), not the content name: every AutoInteraction row's value is the
        // mastery kind its content names (3 mining, 4 gathering, 5 breeding, 6 farming), on both data sets.
        var rows = Tables().SmartPush.All.Where(d => SmartPushNotices.ClassOf(d.Content) == SmartPushNotices.PushClass.AutoInteraction).ToList();
        Assert.That(rows, Is.Not.Empty);
        foreach (var d in rows)
        {
            int kind = d.Content.Replace("Buff", "") switch
            {
                "AutoMining" => 3, "AutoGathering" => 4, "AutoBreeding" => 5, "AutoFarming" => 6, _ => 0,
            };
            Assert.That(d.ActionValue, Is.EqualTo(kind), $"smartpush row {d.Id} {d.Content}");
        }
    }

    [Test]
    [GameData]
    public void SmartPushNoticesGuardsZeroRecipeAndNonPositiveValues()
    {
        var t = Tables();
        var autoPush = t.SmartPush.All.First(d => d.Content is "AutoFarming" or "AutoMining" or "AutoGathering" or "AutoBreeding");
        var mastery = new MasteryData();
        int recipeToReturn = 0;
        var noticesShown = new List<string>();
        var added = new List<(int Recipe, int Count)>();
        var notices = new SmartPushNotices(t.SmartPush, k => t.Common(k) ?? "", (_, _) => "", sharedGatherCounts: mastery.Gathering)
        {
            RecipeOf = _ => recipeToReturn,
            RecipeName = id => t.MasteryRecipeName(id),
            MasteryNotice = noticesShown.Add,
            GatherAdded = (r, c) => added.Add((r, c)),
        };

        // Out of range / unknown recipe (recipe <= 0): silent, no GatherCounts[0] pollution
        recipeToReturn = 0;
        notices.OnPositional(autoPush.Id, 3);
        recipeToReturn = -5;
        notices.OnPositional(autoPush.Id, 2);
        Assert.That(mastery.Gathering, Is.Empty, "recipe <= 0 must not pollute GatherCounts");
        Assert.That(noticesShown, Is.Empty);
        Assert.That(added, Is.Empty);

        // Valid recipe with value <= 0: no count change and no GatherAdded
        recipeToReturn = 60000011;
        notices.OnPositional(autoPush.Id, 0);
        notices.OnPositional(autoPush.Id, -1);
        Assert.That(mastery.Gathering, Is.Empty, "value <= 0 must not increment GatherCounts");
        Assert.That(added, Is.Empty);

        // Positive value increments shared Mastery.Gathering once
        notices.OnPositional(autoPush.Id, 4);
        Assert.That(mastery.Gathering[60000011], Is.EqualTo(4));
        Assert.That(added, Is.EqualTo(new[] { (60000011, 4) }));
    }

    [Test]
    [GameData]
    public void FindNearbyGatheringRecipeRawSkipsCanShowGatheringEffect()
    {
        var t = Tables();
        var miningRow = interactTable.Rows.First(r => r.Type == InteractObjectMessage.KindGathering && t.MasteryRecipes.Find(r.GatheringRecipeId) is { Type: 3 });
        var raw = new XEntity { Id = "ore_raw", ModelName = "MS2InteractObject", Name = "obj_ore_raw" };
        raw.Props["interactID"] = miningRow.Id.ToString();
        raw.Props["Position"] = "0, 0, 0";
        raw.Props["Rotation"] = "0, 0, 0";
        var flat = new FlatModel { Name = "MS2InteractMesh" };
        flat.Mixins.Add("MS2InteractObject");

        var host = new StubInteractHost { ShowEffect = false };
        var objects = new LiveInteractObjects(host, interactTable);
        objects.Attach(new[] { new FieldEntity { Raw = raw, Flat = flat } });

        Func<int, int> typeOf = id => t.MasteryRecipes.Find(id)?.Type ?? 0;
        Assert.That(objects.FindNearbyGatheringRecipe(default, 3, typeOf, checkEffect: true), Is.EqualTo(0),
            "vfunc_6 (checkEffect: true) rejects node when CanShowGatheringEffect is false");
        Assert.That(objects.FindNearbyGatheringRecipe(default, 3, typeOf, checkEffect: false), Is.EqualTo(miningRow.GatheringRecipeId),
            "vfunc_14 (checkEffect: false) returns nearby recipe even when CanShowGatheringEffect is false");
    }

    [Test]
    public void MasteryClearResetsLoadedExpReceivedAndGatheringInPlace()
    {
        var mastery = new MasteryData();
        var gatherRef = mastery.Gathering;
        mastery.Load(new[] { 0, 10, 20, 30, 40, 50, 60 });
        mastery.MarkReceived(1001);
        mastery.AddGathering(60000011, 7);
        Assert.That(mastery.Loaded, Is.True);
        Assert.That(mastery.Get(6), Is.EqualTo(60u));
        Assert.That(mastery.Received, Has.Count.EqualTo(1));
        Assert.That(mastery.Gathering[60000011], Is.EqualTo(7));

        mastery.Clear();

        Assert.That(mastery.Loaded, Is.False);
        Assert.That(mastery.Get(3), Is.EqualTo(0u));
        Assert.That(mastery.Get(6), Is.EqualTo(0u));
        Assert.That(mastery.Received, Is.Empty);
        Assert.That(mastery.Gathering, Is.Empty);
        Assert.That(ReferenceEquals(mastery.Gathering, gatherRef), Is.True, "Clear() must preserve shared dictionary identity");
    }

    [Test]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void CheckDailyRolloverClearsGatheringAcrossMidnightInServerTimeZone()
    {
        var saved = Ms2.Net.MsTime.Save();
        try
        {
            // KST (UTC+9 -> zoneSeconds = -32400, dstHours = 0):
            // 2026-06-15 23:59:59 KST == 2026-06-15 14:59:59 UTC (1781535599)
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            long kst235958 = new DateTimeOffset(2026, 6, 15, 14, 59, 58, TimeSpan.Zero).ToUnixTimeSeconds();
            long kst235959 = kst235958 + 1;
            long kst000000 = kst235958 + 2;

            var mastery = new MasteryData();
            var gatherRef = mastery.Gathering;
            mastery.AddGathering(60000011, 9);

            Assert.That(mastery.CheckDailyRollover(0), Is.False, "non-positive time is ignored");
            Assert.That(mastery.CheckDailyRollover(kst235958), Is.False, "first observation seeds timestamp without clearing");
            Assert.That(mastery.CheckDailyRollover(kst235958), Is.False, "identical timestamp does not clear");
            Assert.That(mastery.CheckDailyRollover(kst235959), Is.False, "same calendar day in server zone does not clear");
            Assert.That(mastery.Gathering[60000011], Is.EqualTo(9));

            Assert.That(mastery.CheckDailyRollover(kst000000), Is.True, "crossing KST midnight clears Gathering");
            Assert.That(mastery.Gathering, Is.Empty);
            Assert.That(ReferenceEquals(mastery.Gathering, gatherRef), Is.True, "midnight clear preserves shared dictionary reference");

            // After Clear(), a later login's first tick seeds without clearing counts loaded from UserEnv 8
            mastery.Clear();
            mastery.AddGathering(60000011, 5);
            Assert.That(mastery.CheckDailyRollover(kst000000 + 86400), Is.False, "Clear() resets lastGatherDayTime");
            Assert.That(mastery.Gathering[60000011], Is.EqualTo(5));
        }
        finally
        {
            Ms2.Net.MsTime.Restore(saved);
        }
    }

    [Test]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void CheckDailyRolloverAllocatesNothingPerTick()
    {
        // The session tick calls CheckDailyRollover(ServerTime) every frame: steady state (same second, new second, and a
        // day change with counts to clear) must stay at 0 B.
        var saved = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            var mastery = new MasteryData();
            long now = new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            mastery.AddGathering(60000011, 3);
            mastery.CheckDailyRollover(now);          // seed + JIT warm-up
            mastery.CheckDailyRollover(now + 86400);  // warm the clear path
            now += 86400;
            long least = long.MaxValue;
            for (int run = 0; run < 3; run++)
            {
                mastery.Gathering[60000011] = 3;      // existing key: no dictionary growth
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 4000; i++)
                {
                    mastery.CheckDailyRollover(now);                  // same second
                    if ((i & 3) == 0) now++;                          // a new second
                }
                now += 86400;
                mastery.CheckDailyRollover(now);                      // a day change that clears
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Assert.That(least, Is.EqualTo(0), "CheckDailyRollover must not allocate per tick");
        }
        finally
        {
            Ms2.Net.MsTime.Restore(saved);
        }
    }

    [Test]
    [GameData]
    public void OtherPlayersHouseScalesLimitsByPointTwoForMarksAndDialog()
    {
        var t = Tables();
        var rice = t.MasteryRecipes.Find(60000011)!; // Rice Paddy (KMS high=10 normal=13; GMS2 high=8)
        Assert.That(rice.HighPropLimit, Is.GreaterThan(5u));

        // Direct Lua formula + LimitState checks matching server MasteryManager.GatherSuccessRate (myHome = 1 vs 0):
        // in another player's house the limits are 0.2x, so the count reaches 0% (Impossible) while the own house is High.
        var gathered = new Dictionary<int, int>();
        int otherLast = -1;
        for (int n = 0; n <= (int)rice.HighPropLimit; n++)
            if (MasteryRecipeTable.LuaGatheringSuccessProp((uint)n, rice.HighPropLimit, rice.NormalPropLimit, "KR", myHome: 0) == 0.0) { otherLast = n; break; }
        Assert.That(otherLast, Is.GreaterThan(0).And.LessThan((int)rice.HighPropLimit), "other-house Rice Paddy hits 0% below the own-house high limit");
        for (int n = 0; n <= otherLast; n++)
        {
            gathered[rice.Id] = n;
            Assert.That(t.MasteryRecipes.LimitState(rice.Id, gathered, myHome: true), Is.EqualTo(0), $"own home Rice Paddy stays High at count {n}");
            int other = t.MasteryRecipes.LimitState(rice.Id, gathered, myHome: false);
            if (n == 0) Assert.That(other, Is.EqualTo(0), "other home starts High");
            if (n == otherLast) Assert.That(other, Is.EqualTo(3), "other home Impossible at the scaled last count");
        }
        Assert.That(MasteryRecipeTable.LuaGatheringSuccessProp((uint)otherLast, rice.HighPropLimit, rice.NormalPropLimit, "KR", myHome: 1), Is.EqualTo(100.0));

        // Higher-limit recipe also passes through Low (state 2) before Impossible (state 3) when myHome == false
        var hiRecipe = t.MasteryRecipes.Recipes(6).FirstOrDefault(r => r.HighPropLimit is >= 15 and < 10000);
        if (hiRecipe != null)
        {
            var seenOtherStates = new HashSet<int>();
            // the scaled limits are 0.2x, and the last count reaches past both: walk up to high + normal
            for (int n = 0; n <= (int)(hiRecipe.HighPropLimit + hiRecipe.NormalPropLimit); n++)
            {
                gathered[hiRecipe.Id] = n;
                seenOtherStates.Add(t.MasteryRecipes.LimitState(hiRecipe.Id, gathered, myHome: false));
            }
            Assert.That(seenOtherStates, Does.Contain(0).And.Contain(1).And.Contain(2).And.Contain(3));
        }

        // MasteryObjectMarkController: same count = 3 shows High/Enabled=1 in own house, Impossible/Enabled=0 in other's house
        var mastery = new MasteryData();
        mastery.Exp[rice.Type] = rice.RequireMastery;
        mastery.AddGathering(rice.Id, otherLast);
        bool isMyHome = true;
        var markCtrl = new MasteryObjectMarkController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            Gathered = () => mastery.Gathering,
            IsMyHome = () => isMyHome,
            PlayerPosition = () => (0, 0, 0),
            ItemName = id => t.ItemName(id) ?? "",
        };
        var markModel = new UiModel(t) { HasLocalPlayer = true };
        var (rt, p) = src.Open(markCtrl.Movie, r => r.Budget = 20_000_000, markCtrl.Libraries);
        var host = new UiHost(p, markCtrl, markModel);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));

        var mark = new MasteryObjectMarkController.Mark();
        string propHigh = t.Common("s_mastery_mark_success_prop_high") ?? "";
        string propZero = t.Common("s_mastery_mark_success_prop_zero") ?? "";

        isMyHome = true;
        markCtrl.UpdateRecipeMarkTexts(rice.Id, mark);
        Assert.That(mark.Prop, Is.EqualTo(propHigh), "own home mark at the scaled last count is High");
        Assert.That(mark.Enabled, Is.EqualTo(1));

        isMyHome = false;
        markCtrl.UpdateRecipeMarkTexts(rice.Id, mark);
        Assert.That(mark.Prop, Is.EqualTo(propZero), "other player's home mark at the scaled last count is Impossible (matches server 0% rate)");
        Assert.That(mark.Enabled, Is.EqualTo(0));

        // MasteryController.RecipeStateText: one rule for every type (the server scales every recipe in a house field),
        // keyed on the rate's owner test (RateMyHome); the home word alone follows the client's FUN_1410d5640 (MyHome)
        var mining = t.MasteryRecipes.Recipes(3).First(r => r.HighPropLimit is >= 10 and < 10000);
        mastery.Exp[mining.Type] = mining.RequireMastery;
        int miningLast = Enumerable.Range(0, (int)mining.HighPropLimit + 1)
            .First(n => MasteryRecipeTable.LuaGatheringSuccessProp((uint)n, mining.HighPropLimit, mining.NormalPropLimit, "KR", myHome: 0) == 0.0);
        mastery.AddGathering(mining.Id, miningLast);
        bool homeField = true, mine = true, rateMine = true;
        var dlg = new MasteryController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            World = () => markModel,
            HomeField = () => homeField,
            MyHome = () => mine,
            RateMyHome = () => rateMine,
        };
        var (rt2, p2) = src.Open(dlg.Movie, r => r.Budget = 20_000_000, dlg.Libraries);
        var host2 = new UiHost(p2, dlg, markModel);
        Assert.That(host2.Load(), Is.True, string.Join("; ", rt2.Errors));
        var stateMethod = typeof(MasteryController).GetMethod("RecipeStateText", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        string DlgState(MasteryRecipeTable.Recipe r) => (string)stateMethod.Invoke(dlg, new object[] { r })!;
        string Common(string k) => t.Common(k) ?? "";
        string Own(MasteryRecipeTable.Recipe r) => t.MasteryRecipes.SuccessDescription(r.Type, r.Id, true, mastery.Gathering, Common, myHome: true);
        string Visitor(MasteryRecipeTable.Recipe r) => t.MasteryRecipes.SuccessDescription(r.Type, r.Id, true, mastery.Gathering, Common, myHome: false);
        Assert.That(Own(rice), Is.Not.EqualTo(Visitor(rice)), "the scaled last count differs between own and visitor rates");
        // the GMS2 client (0x1403ce820) scales breeding and farming only
        bool gms2 = LobbyFeatures.LocaleOf(packs) == "NA";
        Assert.That(Own(mining), gms2 ? Is.EqualTo(Visitor(mining)) : Is.Not.EqualTo(Visitor(mining)));

        (mine, rateMine) = (true, true);
        Assert.That(DlgState(rice), Does.Contain(Own(rice)), "dialog shows High in own house at the scaled last count");
        (mine, rateMine) = (false, false);
        Assert.That(DlgState(rice), Does.Contain(Visitor(rice)), "dialog shows Impossible in other player's house at the scaled last count");
        Assert.That(DlgState(mining), Does.Contain(Visitor(mining)), "the dialog's other types follow the marks' rate");
        homeField = false;
        Assert.That(DlgState(mining), Does.Contain(Own(mining)), "outside a house field nothing is scaled");
    }

    [Test]
    [GameData]
    public void OwnHouseInPlotModeOneShowsTheOwnRateInDialogAndMarks()
    {
        // Own house with the service's f330 == 1 (PlotMode 1): FUN_1410d5640 (CanChange) is false, so the client's home
        // word says "other's home", but the server's owner test (OwnerId == AccountId) rolls the own rate. The dialog's
        // rate must equal the mark's rate and the unscaled Lua value.
        var t = Tables();
        var rice = t.MasteryRecipes.Find(60000011)!;
        int last = -1;
        for (int n = 0; n <= (int)rice.HighPropLimit; n++)
            if (MasteryRecipeTable.LuaGatheringSuccessProp((uint)n, rice.HighPropLimit, rice.NormalPropLimit, "KR", myHome: 0) == 0.0) { last = n; break; }
        Assert.That(last, Is.GreaterThan(0));
        const long own = 5001;
        bool canChange = HomeOptionRows.CanChange(true, f330IsOne: true, own, own);
        bool rateOwn = HomeOptionRows.GatheringMyHome(true, own, own);
        Assert.That((canChange, rateOwn), Is.EqualTo((false, true)));

        var mastery = new MasteryData();
        mastery.Exp[rice.Type] = rice.RequireMastery;
        mastery.AddGathering(rice.Id, last);
        var markModel = new UiModel(t) { HasLocalPlayer = true };
        var markCtrl = new MasteryObjectMarkController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            Gathered = () => mastery.Gathering,
            IsMyHome = () => rateOwn,
            PlayerPosition = () => (0, 0, 0),
            ItemName = id => t.ItemName(id) ?? "",
        };
        var (rt, p) = src.Open(markCtrl.Movie, r => r.Budget = 20_000_000, markCtrl.Libraries);
        Assert.That(new UiHost(p, markCtrl, markModel).Load(), Is.True, string.Join("; ", rt.Errors));
        var mark = new MasteryObjectMarkController.Mark();
        markCtrl.UpdateRecipeMarkTexts(rice.Id, mark);
        Assert.That(mark.Prop, Is.EqualTo(t.Common("s_mastery_mark_success_prop_high") ?? ""), "mark shows the own (unscaled) rate");

        var dlg = new MasteryController
        {
            Table = t.MasteryRecipes,
            Data = mastery,
            World = () => markModel,
            HomeField = () => true,
            MyHome = () => canChange,
            RateMyHome = () => rateOwn,
        };
        var (rt2, p2) = src.Open(dlg.Movie, r => r.Budget = 20_000_000, dlg.Libraries);
        Assert.That(new UiHost(p2, dlg, markModel).Load(), Is.True, string.Join("; ", rt2.Errors));
        var stateMethod = typeof(MasteryController).GetMethod("RecipeStateText", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        string state = (string)stateMethod.Invoke(dlg, new object[] { rice })!;
        string Common(string k) => t.Common(k) ?? "";
        string unscaled = t.MasteryRecipes.SuccessDescription(rice.Type, rice.Id, true, mastery.Gathering, Common, myHome: true);
        Assert.That(t.MasteryRecipes.LimitState(rice.Id, mastery.Gathering, myHome: true), Is.EqualTo(0), "own rate is High at this count");
        Assert.That(state, Does.Contain(unscaled), "dialog rate == mark rate == unscaled Lua value");
        Assert.That(state, Does.StartWith(Common("s_mastery_otherhome")), "the home word keeps the client's CanChange test");
    }

    /// <summary>The global LimitState (0x1403ce820): another player's house counts for breeding and farming only, and its state follows the chance.</summary>
    [TestCase(6, 1, 0)] [TestCase(6, 2, 0)] [TestCase(6, 3, 1)]
    [TestCase(3, 1, 0)] [TestCase(3, 9, 0)] [TestCase(3, 10, 1)]
    public void TheGlobalStateAtAnotherHomeFollowsTheChance(int type, int held, int state)
    {
        var doc = System.Xml.Linq.XDocument.Parse($"<ms2receipe><receipe id='70000001' masteryType='{type}' highPropLimitCount='10' normalPropLimitCount='20'/></ms2receipe>");
        var counts = new Dictionary<int, int> { [70000001] = held };
        Assert.That(new MasteryRecipeTable(doc, locale: "NA").LimitState(70000001, counts, myHome: false), Is.EqualTo(state));
    }

    [Test]
    public void TheGlobalStateAtAnotherHomeIsLowBelowTheOwnHomesNormalChance()
    {
        var doc = System.Xml.Linq.XDocument.Parse("<ms2receipe><receipe id='70000001' masteryType='6' highPropLimitCount='14' normalPropLimitCount='21'/></ms2receipe>");
        var counts = new Dictionary<int, int> { [70000001] = 4 };   // 20.9 %, the own home has 48.4 % at 21
        Assert.That(new MasteryRecipeTable(doc, locale: "NA").LimitState(70000001, counts, myHome: false), Is.EqualTo(2));
        Assert.That(new MasteryRecipeTable(doc).LimitState(70000001, counts, myHome: false), Is.EqualTo(1), "the Korean rule stays");
    }

    /// <summary>The upstream server's list: every home in the first one, the second always empty. Its chance at another home comes from that count.</summary>
    [Test]
    public void AGlobalServerWithAnEmptySecondListHasOneCount()
    {
        const int rice = 60000011;
        var data = new MasteryData { SeparateOtherHomes = true };
        data.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int> { [rice] = 7 }));
        data.AddGathering(rice, 1, myHome: false);
        Assert.That((data.Gathering[rice], data.GatheringOther.Count), Is.EqualTo((8, 0)));
        Assert.That(data.GatheringFor(6, myHome: false), Is.SameAs(data.Gathering));

        var two = new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()) { Second = new Dictionary<int, int> { [rice] = 2 } };
        data.Apply(two);
        data.Apply(new UserEnvMessage.GatheringCounts(new Dictionary<int, int>()));   // the new day of a server with two lists
        data.AddGathering(rice, 1, myHome: false);
        Assert.That((data.Gathering.Count, data.GatheringOther[rice]), Is.EqualTo((0, 1)));

        data.Clear();
        data.AddGathering(rice, 1, myHome: false);
        Assert.That(data.Gathering[rice], Is.EqualTo(1), "another session starts with one list");
    }

    [Test]
    [GameData]
    public void GlobalServersCountOtherHomesInASecondList()
    {
        var t = Tables();
        var rice = t.MasteryRecipes.Find(60000011)!;
        int max = MasteryRecipeTable.LuaGatheringMaxCount(rice.HighPropLimit, rice.NormalPropLimit);
        const int mine = 30000001;
        var counts = new UserEnvMessage.GatheringCounts(new Dictionary<int, int> { [rice.Id] = max }) { Second = new Dictionary<int, int> { [mine] = 4 } };

        var global = new MasteryData { SeparateOtherHomes = true };
        Assert.That(global.Apply(counts), Is.True);
        Assert.That(global.GatheringOther, Is.EqualTo(new Dictionary<int, int> { [mine] = 4 }), "the packet's second list");
        global.AddGathering(rice.Id, 1, myHome: false);
        Assert.That((global.Gathering[rice.Id], global.GatheringOther[rice.Id]), Is.EqualTo((max, 1)), "another player's home counts apart");
        Assert.That(global.GatheringFor(6, myHome: false), Is.SameAs(global.GatheringOther));
        Assert.That(global.GatheringFor(5, myHome: false), Is.SameAs(global.GatheringOther));
        Assert.That(global.GatheringFor(3, myHome: false), Is.SameAs(global.Gathering), "only breeding and farming read the second list");
        Assert.That(global.GatheringFor(6, myHome: true), Is.SameAs(global.Gathering));

        bool myHome = false;
        string State(MasteryData data)
        {
            var c = new MasteryObjectMarkController { Table = t.MasteryRecipes, Data = data, Gathered = () => data.Gathering, IsMyHome = () => myHome };
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
            Assert.That(new UiHost(p, c, new UiModel(t) { HasLocalPlayer = true }).Load(), Is.True, string.Join("; ", rt.Errors));
            var mark = new MasteryObjectMarkController.Mark();
            c.UpdateRecipeMarkTexts(rice.Id, mark);
            return mark.Prop;
        }
        string zero = t.Common("s_mastery_mark_success_prop_zero") ?? "";
        Assert.That(State(global), Is.Not.EqualTo(zero), "own home used up, another home not");
        myHome = true;
        Assert.That(State(global), Is.EqualTo(zero));

        long day = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        global.CheckDailyRollover(day);
        Assert.That(global.CheckDailyRollover(day + 2 * 86400), Is.True);
        Assert.That((global.Gathering.Count, global.GatheringOther.Count), Is.EqualTo((0, 0)), "a new day clears both");

        var korean = new MasteryData();
        korean.AddGathering(rice.Id, max, myHome: false);
        Assert.That((korean.Gathering[rice.Id], korean.GatheringOther.Count), Is.EqualTo((max, 0)), "the Korean client has one list");
        myHome = false;
        Assert.That(State(korean), Is.EqualTo(zero));
    }

    [Test]
    public void GatheringMyHomeCountsAnUnknownOwnerAsOwn()
    {
        Assert.That(HomeOptionRows.GatheringMyHome(false, 7, 9), Is.True, "outside a house");
        Assert.That(HomeOptionRows.GatheringMyHome(true, 9, 9), Is.True, "own house");
        Assert.That(HomeOptionRows.GatheringMyHome(true, 7, 9), Is.False, "another player's house");
        Assert.That(HomeOptionRows.GatheringMyHome(true, 0, 9), Is.True, "owner not received yet");
        Assert.That(HomeOptionRows.GatheringMyHome(true, 7, 0), Is.True, "own account not known yet");
    }
}
