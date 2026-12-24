using System.Collections;
using System.Reflection;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The whole list of places that drop an item slot (riyukuro/MS2Godot#221 follow-up). In the client every one of them goes
/// through Unk_NotifyContext::UnregisterBinding (notifycontext.cpp:190): DestroyItemInfoSlot (itemcustomizecontroller_2.cpp:200),
/// DestroyItemSlotBag's DragSlotBag::ClearSlots (dragslotbag.cpp:42), RemoveMailItemSlot (mailitemslot.cpp:124) and the
/// fitting doll's bag drop (fittingdollslot_3.cpp:43-51). UnregisterBinding's BindData::ClearBinding (:81-92) calls each setter
/// bound to the name with null, so the movie's slot drops its icon. A drop that skipped <see cref="UiModel.UnregisterItemSlot"/>
/// left the earlier icon in the slot.
/// Each site: the controller's own movie is opened on the data set, the names its drop walks are filled (the model's slot and
/// a setter bound through the movie's DataBinding.createBindingImpl, which pushes the slot), then the drop runs. Every name the
/// drop removed or replaced must have had its setter called with null after the drop started.
/// </summary>
[DataFixture]
// opens one movie per site
[NonParallelizable]
public class ItemSlotUnregisterSweepTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiModel Model()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var m = new UiModel(tables) { HasLocalPlayer = true };
        UiFixture.Apply(m);
        return m;
    }

    /// <summary>
    /// One drop site: the type that holds it, the method that drops (no arguments unless <see cref="Args"/>), the members that hold
    /// the names it walks (a string collection, a string field or a constant), and where its controller comes from when the
    /// type is not one.
    /// </summary>
    sealed record Site(string Where, Type Type, string Method, params string[] Members)
    {
        public Func<object> Make;
        public Func<object, UiController> Owner;
        public Func<object, UiModel, object[]> Args;
        public Action<object, List<string>> Seed;
        /// <summary>False when the data set has nothing for the site to drop (the site is counted as skipped).</summary>
        public Func<bool> Present;
        /// <summary>The controller answers its own names from its store, which the sweep seeds without items: the bound setter
        /// starts null and only the null call after the drop is checked.</summary>
        public bool EmptyFill;
    }

    static Site S(string where, Type t, string method, params string[] members) => new(where, t, method, members);

    static readonly Site[] Sites =
    {
        new Site("WorldMapController:326", typeof(WorldMapController), "SetFieldMissionReward", "TypeName") { Make = WorldMap, Present = () => MissionRound(1) != 0, Args = (_, _) => new object[] { MissionRound(1), new Dictionary<string, object>() } },
        new Site("WorldMapController:336", typeof(WorldMapController), "SetFieldMissionReward", "TypeName") { Make = WorldMap, Present = () => MissionRound(3) != 0, Args = (_, _) => new object[] { MissionRound(3), new Dictionary<string, object>() } },
        new Site("WorldMapController:346", typeof(WorldMapController), "SetFieldMissionReward", "TypeName") { Make = WorldMap, Present = () => MissionRound(2) != 0, Args = (_, _) => new object[] { MissionRound(2), new Dictionary<string, object>() } },
        S("CashShopDialogController:330", typeof(CashShopDialogController), "ClearInventoryBag", "invSlots"),
        S("BossRewardPreviewDialogController:126", typeof(BossRewardPreviewDialogController), "ClearBag", "slots"),
        S("CardReverseGameDialogController:124", typeof(CardReverseGameDialogController), "ReleaseBinds", "binds"),
        S("SystemMailNotifyDialogController:263", typeof(SystemMailNotifyDialogController), "DestroySlot", "slot"),
        S("BlueMarbleGameDialogController:113", typeof(BlueMarbleGameDialogController), "ReleaseBinds", "boundIds"),
        S("ItemEnchantTransformDialogController:114", typeof(ItemEnchantTransformDialogController), "Close", "SelectSlot", "targetSlots"),
        S("ItemEnchantTransformDialogController:169", typeof(ItemEnchantTransformDialogController), "DestroyOutputs", "outputNames"),
        S("UnlimitedEnchantDialogController:131", typeof(UnlimitedEnchantDialogController), "DestroyBag", "bagSlots"),
        S("HideAndSeekResultDialogController:73", typeof(HideAndSeekResultDialogController), "ReleaseBoundIcons", "boundIcons"),
        S("QuestDialogController:309", typeof(QuestDialogController), "ClearOpened", "openedSlots"),
        S("VipGoodsShopDialogController:112", typeof(VipGoodsShopDialogController), "ReleaseBindIds", "bindIds"),
        S("LevelUpGuideController:91", typeof(LevelUpGuideController), "Close", "slots"),
        S("IndividualPvPDialogController:137", typeof(IndividualPvPDialogController), "Close", "icons"),
        new Site("MailListController:397", typeof(MailListController), "ClearAttachmentTooltips") { Seed = SeedMail },
        S("ItemExchangeScrollDialogController:121", typeof(ItemExchangeScrollDialogController), "ClearSlots", "infoKeys"),
        S("ItemBreakDialogController:377", typeof(ItemBreakDialogController), "ReleaseRewardBindings", "rewardBinds"),
        S("ItemBreakDialogController:384", typeof(ItemBreakDialogController), "ReleasePreviewBindings", "previewBinds"),
        S("ManufactureDialogController:554-557", typeof(ManufactureDialogController), "Close", "rowKeys", "ingredientKeys", "productKey", "progressKey"),
        S("ItemMultiOpenBoxController:104", typeof(ItemMultiOpenBoxController), "Close", "TypeName"),
        S("DungeonRewardDialogController:465", typeof(DungeonRewardDialogController), "ReleaseBag", "bagSlots"),
        S("ItemExtractionScrollDialogController:242", typeof(ItemExtractionScrollDialogController), "ClearBag", "slots"),
        S("ItemGachaBoxDialogController:413", typeof(ItemGachaBoxDialogController), "ReleaseSlotBinds", "slotBinds"),
        new Site("ItemGachaBoxDialogController:421", typeof(ItemGachaBoxDialogController), "ReleaseBagBinds") { Seed = SeedGachaBags },
        S("DailyMissionController:59", typeof(DailyMissionController), "Close", "slots"),
        S("SmartRecommendDialogController:80", typeof(SmartRecommendNotifyDialogController), "ReleasePreviewSlot", "boundSlotKey"),
        S("SmartRecommendDialogController:187", typeof(SmartRecommendBillingDialogController), "ReleasePreviewSlot", "boundSlotKey"),
        S("TimeRunEventDialogController:49-50", typeof(TimeRunEventDialogController), "Close", "missionSlots", "mapSlots"),
        S("ItemEventOpenBoxController:126", typeof(ItemEventOpenBoxController), "UnbindBoxItem", "boundSlot"),
        S("LevelUpPackageController:42", typeof(LevelUpPackageController), "Close", "rowSlots"),
        S("GambleDialogController:76", typeof(GambleDialogController), "DestroyBinds", "binds"),
        S("RouletteDialogController:121", typeof(RouletteDialogController), "Close", "binds"),
        S("MaidRecipeListDialogController:118", typeof(MaidRecipeListDialogController), "Close", "binds"),
        S("DarkStreamResultDialogController:124", typeof(DarkStreamResultDialogController), "ClearBag", "slots"),
        S("GuildDialogController:578", typeof(GuildDialogController), "DestroyStorageBag", "storageSlots"),
        new Site("PetEvolutionPage:137", typeof(PetEvolutionPage), "DropBags", "ResultSlot") { Make = () => new PetEvolutionPage(new PetSystemDialogController()), Owner = PetOwner },
        S("ItemTreasureMapDialogController:124,328", typeof(ItemTreasureMapDialogController), "Close", "Bind", "bagSlots"),
        new Site("ItemTreasureMapDialogController:246", typeof(ItemTreasureMapDialogController), "ReturnToSelectPage", "Bind") { Seed = (c, _) => c.GetType().GetProperty("State", All)!.SetValue(c, 2) },
        S("AdventureLevelController:48", typeof(AdventureLevelController), "Close", "binds"),
        S("ItemPetBoxDialogController:196", typeof(ItemPetBoxDialogController), "DestroyBag", "bagSlots"),
        S("ItemPetBoxDialogController:417", typeof(ItemPetBoxDialogController), "ReleaseSlotBinds", "slotBinds"),
        S("PvPTeamResultDialogController:231", typeof(PvPTeamResultDialogController), "UnbindRewardSlots", "slots"),
        S("DtEventDialogController:63", typeof(DtEventDialogController), "Close", "binds"),
        new Site("PetRemakeOptionPage:145", typeof(PetRemakeOptionPage), "DropBags", "names") { Make = () => new PetRemakeOptionPage(new PetSystemDialogController()), Owner = PetOwner },
        new Site("PetRemakeOptionPage:465", typeof(PetRemakeOptionPage), "BindItemToSlot") { Make = () => new PetRemakeOptionPage(new PetSystemDialogController()), Owner = PetOwner, Seed = (_, n) => n.Add("PetRemakeOption_sweep"), Args = (_, m) => new object[] { SweepItem(m), "PetRemakeOption_sweep" } },
        S("ItemLulluBoxDialogController:272", typeof(ItemLulluBoxDialogController), "DestroyBag", "bagSlots"),
        S("ItemLulluBoxDialogController:560", typeof(ItemLulluBoxDialogController), "ReleaseSlotBinds", "slotBinds"),
        S("InteriorPreviewDialogController:146", typeof(InteriorPreviewDialogController), "Close", "binds"),
        S("ManufactureStatusController:59", typeof(ManufactureStatusController), "DestroySlots", "slotKeys"),
        new Site("ItemEnchantDialogController:DropBag bagSlots", typeof(ItemEnchantDialogController), "DropBag", "bagSlots") { Args = (o, _) => new[] { Field(o, "bagSlots") } },
        new Site("ItemEnchantDialogController:DropBag equipBagSlots", typeof(ItemEnchantDialogController), "DropBag", "equipBagSlots") { Args = (o, _) => new[] { Field(o, "equipBagSlots") } },
        new Site("ItemEnchantDialogController:237-240", typeof(ItemEnchantDialogController), "ClearFill", "ingredientSlots", "bound") { Seed = SeedEnchantFill },
        S("ItemEnchantDialogController:246", typeof(ItemEnchantDialogController), "ClearSlots", "bound"),
        new Site("MessageBoxData:603", typeof(MessageBoxData), "ReleaseItems") { Make = () => new MessageBoxData(0), Owner = _ => new LevelUpPackageController(), Seed = SeedMessageBox, Args = (_, m) => new object[] { m } },
        S("ItemRemakeOptionDialogController:205", typeof(ItemRemakeOptionDialogController), "DropBag", "bagSlots"),
        new Site("ItemRemakeOptionDialogController:212", typeof(ItemRemakeOptionDialogController), "BindItemToSlot") { Seed = (_, n) => n.Add("ItemRemakeOption_sweep"), Args = (_, m) => new object[] { SweepItem(m), "ItemRemakeOption_sweep", new List<string>() } },
        new Site("ItemExchangeScrollDialogController:121 (dragKeys)", typeof(ItemExchangeScrollDialogController), "ClearSlots") { EmptyFill = true, Seed = SeedDragKeys },
        new Site("PetSystemDialogController:383", typeof(PetSystemDialogController), "ReleaseBag") { EmptyFill = true, Seed = SeedPetBag, Args = (_, _) => new object[] { "PetBagSweep", false } },
        new Site("SkillBookTreeController:Close", typeof(SkillBookTreeController), "Close") { EmptyFill = true, Seed = SeedSkillBook },
        new Site("ItemMergeOptionDialogController:Close", typeof(ItemMergeOptionDialogController), "Close") { EmptyFill = true, Seed = SeedMergeBags },
        new Site("ItemSocketSystemPage:ClearSlots", typeof(ItemSocketSystemPage), "ClearSlots") { Make = SocketPage, Owner = SocketOwner, Seed = SeedSocketPage },
        new Site("GemStoneSwapPage:DestroyGemSlots", typeof(GemStoneSwapPage), "DestroyGemSlots") { EmptyFill = true, Make = GemSwapPage, Owner = SocketOwner, Seed = SeedGemSwap, Args = (_, _) => new object[] { GemStoneSwapPage.SourceGemPrefix } },
        new Site("LapenshardUpgradePanels:DropBag", typeof(LapenshardUpgradeTabPage), "DropBag") { EmptyFill = true, Make = LapenshardPage, Owner = LapenshardOwner, Seed = SeedLapenshardBag, Args = (_, _) => new object[] { LapenshardUpgradeTabPage.SourceBag } },
        S("ItemRemakeOptionDialogController:223-224", typeof(ItemRemakeOptionDialogController), "ReleaseSlotKeys", "names198", "names1b8"),
    };

    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static UiController PetOwner(object page) =>
        (UiController)page.GetType().BaseType!.GetField("c", All)!.GetValue(page);

    static Item SweepItem(UiModel m) =>
        new[] { 15000001, 30000575, 11000001, 20000001 }.Select(id => Item.Create(m.Tables.Items, id, 1)).First(i => i != null);

    /// <summary>The world map with the data set's field mission rewards (CFieldMissionTable).</summary>
    static object WorldMap()
    {
        var w = (WorldMapController)MakeDefault(typeof(WorldMapController));
        w.MissionRewards = Ms2.Ui.WorldMap.FieldMissionTable.Load(packs);
        return w;
    }

    /// <summary>The first field mission round whose reward is of the type (1 item, 2 stat point, 3 skill point), 0 when none is.</summary>
    static int MissionRound(int type) => Ms2.Ui.WorldMap.FieldMissionTable.Load(packs).Rewards.FirstOrDefault(kv => kv.Value.Type == type).Key;

    static object Field(object o, string name)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType)
            if (t.GetField(name, All) is { } f) return f.GetValue(o);
        throw new MissingFieldException(o.GetType().Name, name);
    }

    static void SeedDragKeys(object c, List<string> names)
    {
        var d = (Dictionary<string, (long Target, Item Item)>)Field(c, "dragKeys");
        for (int i = 0; i < 3; i++) { d["ExchSweep." + i] = (0, null); names.Add("ExchSweep." + i); }
    }

    static void SeedPetBag(object c, List<string> names)
    {
        var bag = new PetSlotBag("PetBagSweep", false, new List<(long, int)> { (1, 1), (2, 1) }, 30);
        ((Dictionary<string, PetSlotBag>)Field(c, "bags"))[bag.Name] = bag;
        names.AddRange(bag.Bindings());
    }

    static void SeedSkillBook(object c, List<string> names)
    {
        var l = (List<JobSkill>)Field(c, "bag");
        for (int i = 0; i < 3; i++) { l.Add(new JobSkill((uint)(1000 + i))); names.Add(SkillBookTreeController.BagName + "." + i); }
    }

    static void SeedMergeBags(object c, List<string> names)
    {
        var ctl = (ItemMergeOptionDialogController)c;
        ((List<Item>)Field(c, "mergeItems")).AddRange(new Item[] { null, null });
        ((List<Item>)Field(c, "materialItems")).Add(null);
        for (int i = 0; i < 2; i++) names.Add(ItemMergeOptionDialogController.SlotName(ctl.MergeBag, i));
        names.Add(ItemMergeOptionDialogController.SlotName(ctl.MaterialBag, 0));
    }

    static object SocketPage() => new ItemSocketSystemDialogController().Pages[0];

    static UiController SocketOwner(object page) =>
        (UiController)typeof(ItemSocketSystemPage).GetProperty("Owner", All)!.GetValue(page);

    static object GemSwapPage() => new ItemSocketSystemDialogController().Pages.OfType<GemStoneSwapPage>().First();

    static void SeedGemSwap(object page, List<string> names)
    {
        var d = (Dictionary<string, GemStoneManagePage.SocketRecord>)Field(page, "gemSlots");
        for (int i = 0; i < 2; i++)
        {
            string n = GemStoneSwapPage.SourceGemPrefix + i;
            d[n] = new GemStoneManagePage.SocketRecord();
            names.Add(n);
        }
    }

    static object LapenshardPage()
    {
        var owner = new LapenshardSystemController();
        var page = new LapenshardUpgradeTabPage();
        owner.AddTab(page);
        return page;
    }

    static UiController LapenshardOwner(object page) =>
        (UiController)typeof(LapenshardTabPage).GetProperty("Owner", All)!.GetValue(page);

    static void SeedLapenshardBag(object page, List<string> names)
    {
        var pushed = (HashSet<string>)Field(page, "pushed");
        for (int i = 0; i < 3; i++)
        {
            string n = LapenshardUpgradeTabPage.SourceBag + "." + i;
            pushed.Add(n);
            names.Add(n);
        }
    }

    static void SeedSocketPage(object page, List<string> names)
    {
        var bagType = typeof(ItemSocketSystemPage).GetNestedType("Bag", All)!;
        var bag = Activator.CreateInstance(bagType)!;
        bagType.GetField("Items")!.SetValue(bag, new List<Item> { null, null });
        ((System.Collections.IDictionary)Field(page, "bags"))["SocketBagSweep"] = bag;
        names.Add("SocketBagSweep.0"); names.Add("SocketBagSweep.1");
        ((Dictionary<string, ItemInfoSlot>)Field(page, "infos"))["SocketInfoSweep"] = new ItemInfoSlot("SocketInfoSweep", "itemicon/sweep.png", "sweep", 1, 4, "1");
        names.Add("SocketInfoSweep");
    }

    static void SeedMail(object c, List<string> names)
    {
        var slotName = c.GetType().GetMethod("SlotName", All)!;
        for (int i = 0; i < 5; i++) names.Add((string)slotName.Invoke(slotName.IsStatic ? null : c, new object[] { i })!);
    }

    static void SeedGachaBags(object c, List<string> names)
    {
        var ids = (List<string>)c.GetType().GetField("bagIds", All)!.GetValue(c)!;
        var bags = (Dictionary<string, List<string>>)c.GetType().GetField("bagSlots", All)!.GetValue(c)!;
        var l = new List<string> { "GachaSweep.0", "GachaSweep.1", "GachaSweep.2" };
        ids.Add("GachaSweep");
        bags["GachaSweep"] = new List<string>(l);
        names.AddRange(l);
    }

    static void SeedEnchantFill(object c, List<string> names)
    {
        var ingredients = (List<string>)c.GetType().GetField("ingredientSlots", All)!.GetValue(c)!;
        var bound = (HashSet<string>)c.GetType().GetField("bound", All)!.GetValue(c)!;
        foreach (var n in new[] { "EnchantSweep.0", "EnchantSweep.1" }) { ingredients.Add(n); bound.Add(n); names.Add(n); }
        foreach (var f in new[] { "SelectedSlot", "ResultSlot", "EquipIngredientSlot" })
        {
            string n = (string)c.GetType().GetField(f, All)!.GetValue(null)!;
            bound.Add(n);
            names.Add(n);
        }
    }

    static void SeedMessageBox(object box, List<string> names)
    {
        ((MessageBoxData)box).ItemEntry = new MessageBoxItem { BindId = "MsgBoxData_sweep" };
        names.Add("MsgBoxData_sweep");
    }

    /// <summary>The names a site walks: each collection member gets three, a string field one, a constant (or the type
    /// name property) is its own value.</summary>
    static void SeedMembers(object o, Site s, List<string> names)
    {
        for (int k = 0; k < s.Members.Length; k++)
        {
            string member = s.Members[k];
            string prefix = s.Type.Name + "_sweep" + k + ".";
            var f = o.GetType().GetField(member, All);
            if (f == null)
            {
                var p = o.GetType().GetProperty(member, All) ?? throw new MissingMemberException(s.Type.Name, member);
                names.Add((string)p.GetValue(o)!);
                continue;
            }
            if (f.IsLiteral || (f.IsStatic && f.FieldType == typeof(string))) { names.Add((string)f.GetValue(null)!); continue; }
            if (f.FieldType == typeof(string)) { f.SetValue(o, prefix + "0"); names.Add(prefix + "0"); continue; }
            var coll = f.GetValue(o) ?? throw new InvalidOperationException($"{s.Type.Name}.{member} is null");
            var add = coll.GetType().GetMethod("Add", new[] { typeof(string) }) ?? throw new InvalidOperationException($"{s.Type.Name}.{member} has no Add(string)");
            for (int i = 0; i < 3; i++) { add.Invoke(coll, new object[] { prefix + i }); names.Add(prefix + i); }
        }
    }

    static object MakeDefault(Type t)
    {
        var ctor = t.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
        return ctor.Invoke(args);
    }

    sealed class Seen
    {
        public readonly List<object> Values = new();
    }

    /// <summary>Runs every site on the data set; the failures (a name the drop removed or replaced whose setter kept its value)
    /// and the counts come back.</summary>
    internal static (List<string> Failures, int Sites, int Names, int Skipped) Sweep(bool mute = false)
    {
        var failures = new List<string>();
        int sites = 0, dropped = 0, skipped = 0;
        foreach (var s in Sites)
        {
            var m = Model();
            if (s.Present != null && !s.Present()) { skipped++; TestContext.Out.WriteLine($"{s.Where}: nothing to drop on this data set"); continue; }
            object o;
            try { o = s.Make != null ? s.Make() : MakeDefault(s.Type); }
            catch (Exception ex) { failures.Add($"{s.Where}: not made ({ex.GetBaseException().Message})"); continue; }
            var c = s.Owner != null ? s.Owner(o) : (UiController)o;
            Player player;
            Runtime rt;
            if (!DataMovies.Held(packs, c.Movie)) { skipped++; TestContext.Out.WriteLine($"{s.Where}: {c.Movie} not in this data set"); continue; }
            (rt, player) = src.Open(c.Movie, x => x.Budget = 50_000_000);
            player.StageW = 1280; player.StageH = 720;
            var h = new UiHost(player, c, m);
            if (!h.Load()) { failures.Add($"{s.Where}: {c.Movie} did not load: {string.Join("; ", rt.Errors.Take(3))}"); continue; }
            for (int i = 0; i < 3; i++) player.Tick();
            if (c.IsClosed) c.ResetUnload();
            // the mutation: UnregisterItemSlot still removes the slot but raises nothing
            if (mute) typeof(UiModel).GetField(nameof(UiModel.ItemSlotUnregistered), All)!.SetValue(m, null);

            var names = new List<string>();
            try
            {
                if (s.Seed != null) s.Seed(o, names);
                SeedMembers(o, s, names);
            }
            catch (Exception ex) { failures.Add($"{s.Where}: not filled ({ex.GetBaseException().Message})"); continue; }
            var create = (AsFunction)h.RT.GetProperty(h.RT.GetClass("scaleform.clik.data.DataBinding"), Name.Public("createBindingImpl"));
            var seen = new Dictionary<string, Seen>(StringComparer.Ordinal);
            var slots = new Dictionary<string, ItemInfoSlot>(StringComparer.Ordinal);
            foreach (var n in names.Distinct())
            {
                m.ItemSlots[n] = slots[n] = new ItemInfoSlot(n, "itemicon/sweep.png", "sweep", 1, 4, "1");
                var rec = seen[n] = new Seen();
                create.Call(null, new object[] { n, new AsPlainFunction(h.RT, new NativeMethod("sweep", (_, a) => { rec.Values.Add(a is { Length: > 0 } ? a[0] : null); return null; })), null });
                if (!s.EmptyFill && (rec.Values.Count == 0 || Rt.IsNullish(rec.Values[^1])))
                    failures.Add($"{s.Where}: {n} was not filled (the bound setter got {(rec.Values.Count == 0 ? "no call" : "null")})");
            }
            var mark = seen.ToDictionary(kv => kv.Key, kv => kv.Value.Values.Count);

            var method = s.Type.GetMethods(All).FirstOrDefault(x => x.Name == s.Method && x.GetParameters().Length == (s.Args == null ? 0 : s.Args(o, m).Length));
            if (method == null) { failures.Add($"{s.Where}: no {s.Method}"); continue; }
            try { method.Invoke(o, s.Args?.Invoke(o, m)); }
            catch (TargetInvocationException ex) { failures.Add($"{s.Where}: {s.Method} threw {ex.InnerException?.GetType().Name}: {ex.InnerException?.Message}"); continue; }
            sites++;

            int here = 0;
            foreach (var (n, rec) in seen)
            {
                bool gone = !m.ItemSlots.TryGetValue(n, out var now) || !ReferenceEquals(now, slots[n]);
                if (!gone) continue;
                here++;
                bool cleared = rec.Values.Skip(mark[n]).Any(Rt.IsNullish);
                if (!cleared) failures.Add($"{s.Where}: {s.Method} dropped {n} but its slot kept the icon (no null push)");
            }
            if (here == 0) failures.Add($"{s.Where}: {s.Method} dropped none of {string.Join(", ", seen.Keys)}");
            dropped += here;
            h.Unload();
        }
        return (failures, sites, dropped, skipped);
    }

    [Test]
    [GameData]
    public void EveryDropOfAnItemSlotEmptiesItsBoundSlots()
    {
        var (failures, sites, names, skipped) = Sweep();
        TestContext.Out.WriteLine($"sites {sites} of {Sites.Length}, names dropped {names}, skipped on this data set (no movie or nothing to drop) {skipped}, failures {failures.Count}");
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
        Assert.That(sites, Is.GreaterThanOrEqualTo(Sites.Length - skipped));
    }

    /// <summary>
    /// The sweep sees the cause: with <see cref="UiModel.UnregisterItemSlot"/> not raising <see cref="UiModel.ItemSlotUnregistered"/>
    /// (its subscribers dropped after the movie loads), every site fails.
    /// </summary>
    [Test]
    [GameData]
    public void TheSweepFailsWhenUnregisterDoesNotRaiseTheEvent()
    {
        var (failures, sites, _, _) = Sweep(mute: true);
        int stale = failures.Count(f => f.Contains("kept the icon", StringComparison.Ordinal));
        TestContext.Out.WriteLine($"sites {sites}, stale failures {stale}");
        Assert.That(sites, Is.GreaterThan(0));
        Assert.That(failures.Where(f => f.Contains("kept the icon", StringComparison.Ordinal)).Select(f => f.Split(": ")[0]).Distinct().Count(), Is.EqualTo(sites), "every site that ran keeps a stale icon");
    }

    /// <summary>
    /// The forms that drop a slot of UiModel.ItemSlots without UiModel.UnregisterItemSlot, matched over a whole file's text
    /// (a call split over lines and a null-conditional ?. or ?[ included): a Remove or Clear call, an indexer set to null or default, a cast of the
    /// dictionary (to IDictionary or ICollection, whose Remove the first form cannot see), and an alias (a local, field,
    /// property or argument given the dictionary itself, either branch of a ?: or the right side of ??, whose Remove would
    /// carry another name).
    /// </summary>
    static readonly System.Text.RegularExpressions.Regex[] DropForms =
    [
        new(@"\bItemSlots\s*\??\.\s*(Remove|Clear)\s*\(", System.Text.RegularExpressions.RegexOptions.Singleline),
        new(@"\bItemSlots\s*\??\[[^\]]*\]\s*=\s*(null|default)\b", System.Text.RegularExpressions.RegexOptions.Singleline),
        new(@"\(\s*[\w.]*(Dictionary|Collection)[^()]*\)\s*(\w+\s*\??\.\s*)*ItemSlots\b|\bItemSlots\s+as\b", System.Text.RegularExpressions.RegexOptions.Singleline),
        new(@"(=>?|\breturn|[(,?:])\s*(\w+\s*\??\.\s*)*ItemSlots\s*[;,):]", System.Text.RegularExpressions.RegexOptions.Singleline),
    ];

    /// <summary>The 1-based lines of <paramref name="text"/> that hold a drop form; in UiModel.cs the one Remove inside UnregisterItemSlot is allowed.</summary>
    static List<int> DropLines(string text, bool model)
    {
        var lines = new List<int>();
        foreach (var form in DropForms)
            foreach (System.Text.RegularExpressions.Match m in form.Matches(text))
            {
                // UnregisterBinding's own removal: the event follows it unconditionally
                if (model && text.AsSpan(m.Index).StartsWith("ItemSlots.Remove(name);", StringComparison.Ordinal)
                    && text.AsSpan(m.Index).IndexOf("ItemSlotUnregistered?.Invoke(name)", StringComparison.Ordinal) is >= 0 and < 60) continue;
                if (model && text.AsSpan(m.Index).StartsWith("ItemSlots.Remove(name)", StringComparison.Ordinal)
                    && m.Index > 0 && text[m.Index - 1] == '!') continue;
                int line = 1;
                for (int i = 0; i < m.Index; i++) if (text[i] == '\n') line++;
                lines.Add(line);
            }
        lines.Sort();
        return lines;
    }

    /// <summary>
    /// The census of the drops: outside UiModel.UnregisterItemSlot no source under src/ or game/ drops a slot of
    /// UiModel.ItemSlots in any of <see cref="DropForms"/>, so every drop raises ItemSlotUnregistered (the client's
    /// DestroyItemInfoSlot -> Unk_NotifyContext::UnregisterBinding, notifycontext.cpp:190, always ends in BindData::ClearBinding).
    /// </summary>
    [Test]
    public void NoSourceDropsAnItemSlotWithoutUnregister()
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var found = new List<string>();
        int files = 0;
        foreach (var dir in new[] { "src", "game" })
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
                files++;
                bool model = path.EndsWith($"{Path.DirectorySeparatorChar}UiModel.cs", StringComparison.Ordinal);
                foreach (int line in DropLines(File.ReadAllText(path), model))
                    found.Add($"{Path.GetRelativePath(root, path)}:{line}");
            }
        Assert.That(files, Is.GreaterThan(100));
        Assert.That(found, Is.Empty);
    }

    /// <summary>
    /// The census sees every drop form, the ones a line-by-line Remove match missed included, and leaves the reads and the
    /// sets of a fresh slot alone.
    /// </summary>
    [TestCase("Model.ItemSlots.Remove(name);", 1)]
    [TestCase("Model.ItemSlots\n    .Remove(name);", 1)]
    [TestCase("Model.ItemSlots.Clear();", 1)]
    [TestCase("Model.ItemSlots[name] = null;", 1)]
    [TestCase("Model.ItemSlots[$\"a{i}\"] =\n  default;", 1)]
    [TestCase("((IDictionary<string, ItemInfoSlot>)Model.ItemSlots).Remove(name);", 1)]
    [TestCase("((ICollection<KeyValuePair<string, ItemInfoSlot>>)ItemSlots).Remove(kv);", 1)]
    [TestCase("var d = Model.ItemSlots;\nd.Remove(name);", 1)]
    [TestCase("Dictionary<string, ItemInfoSlot> Slots => Host.Model.ItemSlots;", 1)]
    [TestCase("Drop(Model.ItemSlots, name);", 1)]
    [TestCase("(Model.ItemSlots as IDictionary<string, ItemInfoSlot>)?.Remove(name);", 1)]
    [TestCase("Model?.ItemSlots?.Remove(name);", 1)]
    [TestCase("Host.Model.ItemSlots\n    ?.Clear();", 1)]
    [TestCase("Model.ItemSlots?[name] = null;", 1)]
    [TestCase("var d = Host?.Model?.ItemSlots;", 1)]
    [TestCase("Drop(Host?.Model.ItemSlots, name);", 1)]
    [TestCase("var d = open ? Model.ItemSlots : other;", 1)]
    [TestCase("var d = open ? other : Host.Model.ItemSlots;", 1)]
    [TestCase("var d = other ?? Model.ItemSlots;", 1)]
    [TestCase("Model.ItemSlots[name] = new ItemInfoSlot(item);", 0)]
    [TestCase("Model?.ItemSlots?.TryGetValue(name, out var s);", 0)]
    [TestCase("if (Model.ItemSlots.TryGetValue(name, out var s)) return s;", 0)]
    [TestCase("var s = Model.ItemSlots[name];", 0)]
    [TestCase("foreach (var kv in model.ItemSlots) n++;", 0)]
    [TestCase("if (open) Model.ItemSlots.TryGetValue(name, out var s);", 0)]
    [TestCase("Use(Model.ItemSlots[name], 1);", 0)]
    [TestCase("bool had = Model.ItemSlots.ContainsKey(name);", 0)]
    [TestCase("var n = open ? Model.ItemSlots.Count : 0;", 0)]
    public void TheCensusSeesEveryDropForm(string code, int hits)
    {
        Assert.That(DropLines(code, model: false), Has.Count.EqualTo(hits), code);
    }
}
