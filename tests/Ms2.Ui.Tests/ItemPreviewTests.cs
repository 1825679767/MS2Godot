using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item preview window (uiitempreviewdialog, UI 0x4ec2; needs MS2_DATA): OpenPreview's refusals and notices, the
/// shown item, the movie's message and initData, the close.</summary>
[DataFixture]
public class ItemPreviewTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    sealed class Rig
    {
        public ItemPreviewController C = new();
        public List<string> Notices = new();
        public UiModel Model;
        public Item Item;
        public long Now = 1000;

        public Rig(bool player = true)
        {
            Packs();
            Model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = player };
            foreach (int id in new[] { 11300001, 12000001, 20000001, 20000002, 30000001 })
                if ((Item = Item.Create(Model.Tables.Items, id, 1)) != null && !Item.Data.IsGemItem && Item.Data.FunctionName != "ItemChangeBeauty") break;
            if (Item == null) Assert.Ignore("no known item");
            C.Notice = Notices.Add;
            C.Now = () => Now;
        }
    }

    [GameData]
    [Test]
    public void ARefusedItemShowsItsNoticeAndOpensNothing()
    {
        var r = new Rig();
        Assert.That(r.C.Open(r.Model, null, 1), Is.False);
        Assert.That(r.C.Open(new Rig(player: false).Model, r.Item, 1), Is.False, "no local player");

        int old = r.Item.Data.DoNotPreview;
        r.Item.Data.DoNotPreview = 1;
        try
        {
            Assert.That(r.C.Open(r.Model, r.Item, 1), Is.False);
            Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common(ItemPreviewController.NotPreviewableText) }));
            Assert.That(r.C.Shown, Is.Null);
        }
        finally { r.Item.Data.DoNotPreview = old; }

        r.Notices.Clear();
        r.Item.ExpiryTime = 500;
        Assert.That(r.C.Open(r.Model, r.Item, 1), Is.False);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common(ItemPreviewController.ExpiredText) }));
        Assert.That(r.C.Shown, Is.Null);
    }

    [GameData]
    [Test]
    public void AnOpenedItemIsShownWithItsModeAndNoNotice()
    {
        var r = new Rig();
        r.Item.ExpiryTime = 5000;                       // not expired yet
        Assert.That(r.C.Open(r.Model, r.Item, 1), Is.True);
        Assert.That(r.Notices, Is.Empty);
        Assert.That(r.C.Arg, Is.EqualTo(1));
        Assert.That(r.C.Source, Is.SameAs(r.Item));
        Assert.That(r.C.Data, Is.SameAs(r.Item.Data));
    }

    /// <summary>The movie loaded over the controller's item (its OnLoadComplete runs in Load).</summary>
    static (UiHost Host, Runtime Rt) Load(Rig r) => Load(r.C, r.Model);

    static (UiHost Host, Runtime Rt) Load(ItemPreviewController c, UiModel model)
    {
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (host, rt);
    }

    static bool ActionListShown(UiHost host) => Rt.ToBoolean(host.Get(host.Child("m_actionList"), "visible"));

    [GameData]
    [Test]
    public void TheMovieLoadsDrivesItsRenderTargetAndTheCloseClearsTheItem()
    {
        var r = new Rig();
        Assert.That(r.Item.Data.IsEquip, Is.True, "the rig's item is an equipment item");
        r.Item.Uid = 0x7000_0000_0000_0123;
        Assert.That(r.C.Open(r.Model, r.Item, 1), Is.True);
        Assert.That(r.C.Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pc));
        var (host, rt) = Load(r);
        Assert.That(ActionListShown(host), Is.True, "initData's showActionList for an equipment item");
        Assert.That(rt.Errors, Is.Empty);

        int closed = 0;
        r.C.Closed += () => closed++;
        r.C.Close();
        r.C.Close();
        Assert.That(closed, Is.EqualTo(1));
        Assert.That(r.C.Shown, Is.Null);
        Assert.That(r.C.Source, Is.Null);
    }

    /// <summary>
    /// The pose list initData shows for a worn item (m_actionList: AvatarController.buildActionList's m_pose01-03 in one ButtonGroup) sends
    /// OnAvatarClickPose with the group's selectedIndex; vfunc_28 hands it to the preview's avatar (ItemPreview::OnAvatarEvent
    /// @0x140d3d580), a UIAvatarPC, whose vfunc_27 (@0x1418bac20) runs SetPose (@0x1418bd860): the start angle again, the pose played.
    /// </summary>
    [GameData]
    [Test]
    public void APoseButtonPlaysItsPoseAndTurnsTheAvatarBack()
    {
        var r = new Rig();
        Assert.That(r.C.Open(r.Model, r.Item, 1), Is.True);
        var (host, rt) = Load(r);
        Assert.That(ActionListShown(host), Is.True);
        var a = r.C.AvatarControl;
        Assert.That(a, Is.Not.Null);
        var poses = new List<int>();
        a.PoseChanged += poses.Add;
        float start = a.Angle.Z;
        a.MouseDown(1);
        a.MouseMove(100, 0, 1);
        Assert.That(a.Angle.Z, Is.Not.EqualTo(start).Within(1e-3));
        var p = host.Player;
        var list = host.Child("m_actionList") as AsDisplayObject;
        Assert.That(list, Is.Not.Null);
        foreach (var (name, index) in new[] { ("m_pose02", 1), ("m_pose03", 2), ("m_pose01", 0) })
        {
            var button = host.FindNamed(name, list);
            Assert.That(button, Is.Not.Null, name);
            var b = button.GetBounds(null);
            p.MouseMove(b.X + b.W / 2, b.Y + b.H / 2);
            p.MouseButton(true);
            p.MouseButton(false);
            for (int i = 0; i < 3; i++) p.Tick();
            Assert.That(poses.LastOrDefault(-1), Is.EqualTo(index), name);
        }
        Assert.That(poses, Is.EqualTo(new[] { 1, 2, 0 }));
        Assert.That(a.Angle, Is.EqualTo((0f, 0f, AvatarControl.PlayerStartZ)), "FUN_1418ba340: the PC preset FUN_141b48480(1, 0)");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void OnlyTheAvatarEventsTheClientAnswersReachTheHostAndAnyCaseWorks()
    {
        var c = new ItemPreviewController();
        var seen = new List<string>();
        c.AvatarEvent = (n, _) => { seen.Add(n); return true; };
        foreach (var n in new[] { "OnAvatarMouseDown", "onavatarmousewheel", "OnAvatarMouseMove", "OnAvatarSkinColor", "OnAvatarClickPose" })
            Assert.That(c.OnCallback(n, new object[] { 1 }), Is.True, n);
        Assert.That(seen, Has.Count.EqualTo(5));
        // OnAvatarMouseUp and OnUnEquip: the client's dialog does not answer them.
        Assert.That(c.OnCallback("OnAvatarMouseUp", new object[0]), Is.False);
        Assert.That(c.OnCallback("OnUnEquip", new object[0]), Is.False);
        Assert.That(seen, Has.Count.EqualTo(5));
    }

    [GameData]
    [Test]
    public void TheEquipSlotShowsTheItemWithItsUidAndTheItemTooltip()
    {
        var r = new Rig();
        r.Item.Uid = 0x7000_0000_0000_0123;
        Assert.That(r.C.Open(r.Model, r.Item, 1), Is.True);
        var (host, rt) = Load(r);
        Assert.That(rt.Errors, Is.Empty);

        var slot = r.C.EquipSlot.ToDictionary(m => m.Item1, m => m.Item2);
        Assert.That(slot["itemID"], Is.EqualTo((uint)r.Item.Data.Id));
        Assert.That(slot["itemGUID"], Is.EqualTo("8070450532247929123"), "0x100: the uid as text");
        Assert.That(slot["disableDrag"], Is.EqualTo(1), "0x400");
        Assert.That(slot.ContainsKey("itemName"), Is.True, "0x800");

        var box = host.Child("m_equipContainer");
        Assert.That(Rt.ToNumber(host.Get(box, "numChildren")), Is.EqualTo(1), "equipItem(0x81) made the icon");
        var icon = host.Invoke(box, "getChildAt", 0);
        Assert.That(host.Get(icon, "_externalGetTooltip"), Is.InstanceOf<AsPlainFunction>(), "the icon's tooltip is GetItemTooltip");
        var tip = ((AsFunction)host.Get(icon, "_externalGetTooltip")).Call(null, Array.Empty<object>());
        Assert.That(Rt.ToNumber(host.Get(tip, "tooltipAlign")), Is.EqualTo(5));
        Assert.That(Rt.ToString(host.Get(tip, "tooltip")), Is.EqualTo("export_common_tooltip_kindsItem"));
        Assert.That(Rt.ToString(host.Get(tip, "itemName")), Is.EqualTo(slot["itemName"]), "the source item's tooltip");
    }

    [Test]
    [GameData]
    public void TheAvatarAndTheActionListFollowTheItemKind()
    {
        Packs();
        var tables = new GameTables(packs, "en");
        var seen = new Dictionary<string, (int Id, ItemPreviewController.AvatarKind Avatar, bool Actions)>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            string kind = d.IsEquip ? "equip" : d.IsRideItem ? "ride" : d.IsSkillItem ? "skill" : d.Type == 0x18 ? "emotion"
                : d.IsInstallItem ? "install" : d.IsPetItem ? "pet" : d.IsConsumable ? "consumable" : null;
            if (kind == null || seen.ContainsKey(kind)) continue;
            seen[kind] = (id, ItemPreviewController.AvatarFor(d), ItemPreviewController.ShowsActionList(d));
        }
        TestContext.Out.WriteLine(string.Join("\n", seen.Select(kv => $"{kv.Key}: {kv.Value}")));
        Assert.That(seen.Keys, Is.SupersetOf(new[] { "equip", "ride", "install", "pet", "consumable" }));
        Assert.That(seen["equip"].Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pc));
        Assert.That(seen["equip"].Actions, Is.True);
        Assert.That(seen["ride"].Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pc));
        Assert.That(seen["ride"].Actions, Is.False);
        if (seen.TryGetValue("skill", out var skill)) Assert.That(skill.Actions, Is.False);
        if (seen.TryGetValue("emotion", out var emotion)) Assert.That((emotion.Avatar, emotion.Actions), Is.EqualTo((ItemPreviewController.AvatarKind.Pc, false)));
        Assert.That(seen["install"].Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Cube));
        Assert.That(seen["pet"].Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pet));
        Assert.That(seen["consumable"].Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.None));
    }

    [Test]
    [GameData]
    public void ARideItemHidesTheActionList()
    {
        var r = new Rig();
        var ride = ItemFunctionSweepTests.ItemIds(packs).Select(id => r.Model.Tables.Items.Get(id)).FirstOrDefault(d => d is { IsRideItem: true, DoNotPreview: 0 });
        if (ride == null) Assert.Ignore("no ride item");
        Assert.That(r.C.Open(r.Model, Item.Create(r.Model.Tables.Items, ride.Id, 1), 1), Is.True);
        var (host, rt) = Load(r);
        Assert.That(ActionListShown(host), Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AShopItemWithAPaletteAndNoDefaultColourSaysItsColourIsRandom()
    {
        var r = new Rig();
        var models = r.Model.Tables.ItemModels;
        var dyed = ItemFunctionSweepTests.ItemIds(packs).Select(id => r.Model.Tables.Items.Get(id))
            .FirstOrDefault(d => d is { DoNotPreview: 0, IsGemItem: false } && d.FunctionName != "ItemChangeBeauty"
                && models.ForItem(d) is { Palette: not 0 } m && m.DefaultColor(0) == -1);
        if (dyed == null) Assert.Ignore("no item with a palette and no default colour");
        TestContext.Out.WriteLine($"item {dyed.Id}");
        foreach (var (arg, text) in new[] { (1, ItemPreviewController.NoSlotText), (0, ItemPreviewController.PlainText) })
        {
            var c = new ItemPreviewController { Notice = r.Notices.Add, Now = () => r.Now };
            Assert.That(c.Open(r.Model, Item.Create(r.Model.Tables.Items, dyed.Id, 1), arg), Is.True);
            var (host, _) = Load(c, r.Model);
            Assert.That(c.Message, Is.EqualTo(r.Model.Tables.Common(text)), $"mode {arg}");
            Assert.That(Rt.ToString(host.Get(host.Child("m_message"), "text")), Is.EqualTo(c.Message));
        }
        if (models.ForItem(r.Item.Data) is { Palette: not 0 } own && own.DefaultColor(0) == -1) return;
        var plain = new ItemPreviewController();
        Assert.That(plain.Open(r.Model, r.Item, 1), Is.True);
        Load(plain, r.Model);
        Assert.That(plain.Message, Is.EqualTo(r.Model.Tables.Common(ItemPreviewController.PlainText)), "an item with a default colour or no palette");
    }

    [Test]
    [GameData]
    public void EveryItemHasItsAvatarActionListMessageAndEquipSlot()
    {
        Packs();
        var model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
        var kinds = new SortedDictionary<string, int>();
        int items = 0, refused = 0, noSlotText = 0, noActions = 0;
        var failed = new List<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (model.Tables.Items.Get(id) is not { } d) continue;
            items++;
            var item = Item.Create(model.Tables.Items, id, 1);
            var c = new ItemPreviewController();
            try
            {
                if (!c.Open(model, item, 1)) { refused++; continue; }
                kinds[c.Avatar.ToString()] = kinds.GetValueOrDefault(c.Avatar.ToString()) + 1;
                if (c.Avatar == ItemPreviewController.AvatarKind.Pc && !ItemPreviewController.ShowsActionList(d)) noActions++;
                if (model.Tables.ItemModels.ForItem(d) is { Palette: not 0 } m && m.DefaultColor(0) == -1) noSlotText++;
                var slot = new List<(string, object)>();
                if (!ItemSlot.Build(slot, item, true, ItemPreviewController.EquipSlotFlags, model) || !slot.Any(x => x.Item1 == "itemGUID"))
                    failed.Add($"{id}: no slot");
            }
            catch (Exception e) { failed.Add($"{id}: {e.GetType().Name} {e.Message}"); }
        }
        TestContext.Out.WriteLine($"items {items}: refused {refused} (doNotPreview, a gem or a beauty coupon), avatars " +
                                  string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")) +
                                  $"; {noActions} on the PC avatar without the action list; {noSlotText} with the random colour text in mode 1");
        foreach (var f in failed.Take(20)) TestContext.Out.WriteLine("  " + f);
        Assert.That(failed, Is.Empty);
        Assert.That(kinds.GetValueOrDefault("Pc"), Is.GreaterThan(0));
    }

    /// <summary>ApplyItemToAvatar's order (itempreview.cpp:604-)): a skill item takes the glide branch (FUN_1418bced0) and no other, then
    /// emotion, then instrument. Every item: the three never overlap, a glide item's id has its Table/glideData.xml row, and the
    /// three kinds are all in the data.</summary>
    [Test]
    [GameData]
    public void EveryItemTakesOneOfTheGlideEmotionOrInstrumentBranches()
    {
        Packs();
        var model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
        var glides = Ms2.Ui.Skills.GlideDataTable.Shared(packs);
        int glide = 0, emotion = 0, instrument = 0, noRow = 0, instrumentItems = 0, instrumentRefused = 0, instrumentOffPc = 0;
        var failed = new List<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (model.Tables.Items.Get(id) == null) continue;
            var c = new ItemPreviewController { Notice = _ => { }, Now = () => 1000 };
            bool isInstrument = ItemPreviewCamera.IsInstrumentItem(model.Tables.Items.Get(id));
            bool opened = c.Open(model, Item.Create(model.Tables.Items, id, 1), 1);
            if (isInstrument) { instrumentItems++; if (!opened) instrumentRefused++; else if (c.Avatar != ItemPreviewController.AvatarKind.Pc) instrumentOffPc++; }
            if (!opened || c.Avatar != ItemPreviewController.AvatarKind.Pc) continue;
            int kinds = (c.IsGlideItem ? 1 : 0) + (c.EmotionSkill != null ? 1 : 0) + (c.InstrumentRow != null ? 1 : 0);
            if (kinds > 1) failed.Add($"{id}: {kinds} branches");
            if (c.IsGlideItem)
            {
                glide++;
                if (glides.Find(c.GlideItemId) == null) { noRow++; failed.Add($"{id}: glide item id {c.GlideItemId} has no row"); }
            }
            if (c.EmotionSkill != null) emotion++;
            if (c.InstrumentRow != null) instrument++;
        }
        TestContext.Out.WriteLine($"glide items {glide} ({noRow} without a glide row), emotion items {emotion}, instrument items {instrument} of {instrumentItems} (refused {instrumentRefused}, off the PC avatar {instrumentOffPc})");
        foreach (var f in failed.Take(20)) TestContext.Out.WriteLine("  " + f);
        Assert.That(failed, Is.Empty);
        Assert.That(instrument, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void EveryTombFishingOrSwimGemPlaysItsGemOnThePcAvatar()
    {
        // ApplyItemToAvatar's gem branch (itempreview.cpp:613-620): a gem of subtype 5, 8 or 6 that is no action item goes on the PC
        // avatar through FUN_1418bc110 (AvatarPC::EquipItem: the tomb, fishing or swim state) with the gem CreatePreviewItem made
        // (CreateGem(subtype, Param1), :226-241)
        Packs();
        var model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
        var counts = new SortedDictionary<int, int> { [5] = 0, [6] = 0, [8] = 0 };
        int refused = 0, total = 0;
        var failed = new List<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            var d = model.Tables.Items.Get(id);
            if (d is not { IsGemItem: true, GemSubtype: 5 or 8 or 6 }) continue;
            total++;
            var c = new ItemPreviewController { Notice = _ => { }, Now = () => 1000 };
            if (!c.Open(model, Item.Create(model.Tables.Items, id, 1), 1)) { refused++; continue; }
            if (c.Avatar != ItemPreviewController.AvatarKind.Pc) { failed.Add($"{id}: avatar {c.Avatar}"); continue; }
            if (c.GemKind != d.GemSubtype || c.GemItemId != id || c.GemDataId != d.GemParam) { failed.Add($"{id}: gem {c.GemKind}/{c.GemItemId}/{c.GemDataId}"); continue; }
            counts[d.GemSubtype]++;
        }
        var plain = new ItemPreviewController { Notice = _ => { }, Now = () => 1000 };
        var r = new Rig();
        Assert.That(plain.Open(r.Model, r.Item, 1), Is.True);
        Assert.That(plain.GemKind, Is.Zero, "no gem for an item that is none");
        TestContext.Out.WriteLine($"gems {total}: tomb(5) {counts[5]}, swim(6) {counts[6]}, fishing(8) {counts[8]}, refused {refused}");
        foreach (var f in failed.Take(20)) TestContext.Out.WriteLine("  " + f);
        Assert.That(failed, Is.Empty);
        Assert.That(counts.Values.Sum(), Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void PackageBeautyCouponAndGemItemsResolveTheirPreviewAvatarAndDressList()
    {
        var r = new Rig();
        var ids = ItemFunctionSweepTests.ItemIds(packs);

        // 1. Package item: resolves drop-box equips and Dress replaces conflicting worn slots.
        ItemData pkg = null;
        foreach (int id in ids)
        {
            var d = r.Model.Tables.Items.Get(id);
            if (d == null || d.DoNotPreview != 0 || !ItemPreviewController.IsPackageItem(d)) continue;
            var probe = new ItemPreviewController();
            if (probe.Open(r.Model, Item.Create(r.Model.Tables.Items, id, 1), 1) && probe.PackageItems.Count > 0)
            {
                pkg = d;
                var own = new List<Ms2.Net.Packets.EquipItem>
                {
                    new() { Id = r.Item.ItemId, Slot = Ms2.Net.Packets.EquipSlot.CL, Rarity = 1, Amount = 1 },
                };
                var dressed = probe.Dress(own);
                Assert.That(probe.Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pc));
                Assert.That(probe.AvatarControl, Is.Not.Null);
                Assert.That(dressed.Count, Is.GreaterThanOrEqualTo(1));
                Assert.That(dressed.Any(e => probe.PackageItems.Any(p => p.Id == e.Id)), Is.True, "package equips applied");
                // AvatarControl receives mouse/wheel events directly when AvatarEvent is unset.
                bool zoomed = false;
                probe.AvatarControl.Zoom += _ => zoomed = true;
                Assert.That(probe.OnCallback("OnAvatarMouseWheel", new object[] { 120 }), Is.True);
                Assert.That(zoomed, Is.True);
                break;
            }
        }
        Assert.That(pkg, Is.Not.Null, "expected at least one previewable equip package in data");

        // 2. Beauty coupon (ItemChangeBeauty): resolves coupon item and opens PC avatar.
        var beauty = ids.Select(id => r.Model.Tables.Items.Get(id))
            .FirstOrDefault(d => d is { DoNotPreview: 0 } && d.FunctionName == "ItemChangeBeauty"
                && d.FunctionArgs.Count > 0 && d.FunctionArgInt(0, 0) is > 0 and var pid
                && r.Model.Tables.BeautyCoupons.CouponsOf((uint)pid).Length > 0);
        if (beauty != null)
        {
            var c = new ItemPreviewController();
            var srcItem = Item.Create(r.Model.Tables.Items, beauty.Id, 1);
            Assert.That(c.Open(r.Model, srcItem, 1), Is.True, $"beauty coupon {beauty.Id}");
            Assert.That(c.Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pc));
            Assert.That(c.Shown, Is.Not.SameAs(srcItem), "CreatePreviewItem resolves coupon item");
        }

        // 3. Gem subtype 5: PC avatar with ShowPlayerEquip == false (strips worn gear).
        var gem5 = ids.Select(id => r.Model.Tables.Items.Get(id))
            .FirstOrDefault(d => d is { DoNotPreview: 0, IsGemItem: true, GemSubtype: 5 });
        if (gem5 != null)
        {
            var c = new ItemPreviewController();
            Assert.That(c.Open(r.Model, Item.Create(r.Model.Tables.Items, gem5.Id, 1), 1), Is.True, $"gem {gem5.Id}");
            Assert.That(c.Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pc));
            Assert.That(c.ShowPlayerEquip, Is.False);
            var dressed = c.Dress(new[] { new Ms2.Net.Packets.EquipItem { Id = r.Item.ItemId, Slot = Ms2.Net.Packets.EquipSlot.CP } });
            Assert.That(dressed, Is.Empty, "gem subtype 5 does not show player's own equip");
        }

        // 4. Pet-skin gem (type 11): FUN_141b494f0 resolves pet row -> AvatarKind.Pet + PetAvatar.
        var anyGem = ids.Select(id => r.Model.Tables.Items.Get(id)).FirstOrDefault(d => d is { DoNotPreview: 0, IsGemItem: true });
        var anyPetItem = ids.Select(id => r.Model.Tables.Items.Get(id))
            .FirstOrDefault(d => d is { IsPetItem: true } && d.PetId > 0 && r.Model.Tables.Pets.Find((uint)d.PetId) != null);
        if (anyGem != null && anyPetItem != null)
        {
            var skinGem = Item.Create(r.Model.Tables.Items, anyGem.Id, 1);
            skinGem.Record = new Ms2.Net.Packets.EquipItem { Id = anyGem.Id, GemType = ItemPreviewController.GemPetSkinType, GemPetId = anyPetItem.PetId };
            var c = new ItemPreviewController();
            Assert.That(c.Open(r.Model, skinGem, 1), Is.True);
            Assert.That(c.Avatar, Is.EqualTo(ItemPreviewController.AvatarKind.Pet));
            Assert.That(c.PetAvatar, Is.Not.Null);
        }
    }

    [Test]
    [GameData]
    public void MouseCursorLockHoldsPreviewCursorUntilUnlocked()
    {
        var r = new Rig();
        var cursor = new MouseCursorController();
        var (rt, p) = src.Open(cursor.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, cursor, r.Model);
        host.Load();
        for (int i = 0; i < 5 && !cursor.Ready; i++) p.Tick();
        Assert.That(cursor.Ready, Is.True, "initializeClass(root, cursor)");
        Assert.That(MouseCursorController.Preview, Is.EqualTo(4));

        cursor.ChangeType(MouseCursorController.Preview);
        cursor.Lock();
        Assert.That(cursor.GetCursorType(), Is.EqualTo(MouseCursorController.Preview));

        cursor.ChangeType(MouseCursorController.Hand);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(MouseCursorController.Preview), "locked cursor ignores ChangeType");

        cursor.Unlock();
        cursor.ChangeType(MouseCursorController.Hand);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(MouseCursorController.Hand));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void PreviewAvatarZoomAllocatesZeroBytesPerFrameAndLogsOpenCost()
    {
        var r = new Rig();
        var zoom = new AvatarZoom(320f, 140f, 900f, 1200f, 5);
        zoom.Start(true);
        // Warm up JIT before measuring allocations.
        zoom.Update(1f / 60f);

        long idleAndZoomBytes = Alloc.Least(() => { for (int i = 0; i < 120; i++) zoom.Update(1f / 60f); });
        Assert.That(idleAndZoomBytes, Is.EqualTo(0), "AvatarZoom.Update must allocate 0 bytes per frame");

        // Measure controller Open + Dress cost (warm).
        var warm = new ItemPreviewController();
        warm.Open(r.Model, r.Item, 1);
        warm.Dress(Array.Empty<Ms2.Net.Packets.EquipItem>());

        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        var c = new ItemPreviewController();
        Assert.That(c.Open(r.Model, r.Item, 1), Is.True);
        var worn = c.Dress(Array.Empty<Ms2.Net.Packets.EquipItem>());
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        TestContext.Out.WriteLine($"item preview controller open+dress: {ms:F3} ms, {bytes} B, worn={worn.Count}, perFrameAlloc={idleAndZoomBytes} B");
        Assert.That(worn.Count, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void SmartDropGenderedPackageIncludesMatchingGenderAndJobEquips()
    {
        var r = new Rig();
        var ids = ItemFunctionSweepTests.ItemIds(packs);
        ItemData smartPkg = null;
        ItemData droppedEquip = null;
        var raw = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
        var filtered = new List<ItemDropEntry>();

        // Find a real package whose drop box has a gendered/job-specific equip dropped by filtered GetBoxItems(job=0, gender=2).
        foreach (int id in ids)
        {
            var d = r.Model.Tables.Items.Get(id);
            if (d == null || d.DoNotPreview != 0 || !ItemPreviewController.IsPackageItem(d)) continue;
            int boxId = ItemTooltip.BoxId(d, r.Model.Tables);
            if (boxId == 0) continue;
            raw.Clear(); filtered.Clear();
            r.Model.Tables.IndividualDrops.GetBoxItems(boxId, raw);
            r.Model.Tables.IndividualDrops.GetBoxItems(r.Model.Tables.Items, boxId, 0, 2, false, filtered);
            var filteredIds = new HashSet<int>(filtered.Select(e => e.ItemId));
            foreach (var (entry, _) in raw)
            {
                if (filteredIds.Contains(entry.ItemId)) continue;
                var child = r.Model.Tables.Items.Get(entry.ItemId);
                if (child is { IsEquip: true }) { smartPkg = d; droppedEquip = child; break; }
            }
            if (smartPkg != null) break;
        }
        Assert.That(smartPkg, Is.Not.Null, "data set has a smart-drop package with gendered or job-specific equips");

        r.Model.Player.Gender = droppedEquip.IsGenderAllowed(0) ? 0 : 1;
        int matchJob = droppedEquip.JobLimit.FirstOrDefault(j => j != 0 && droppedEquip.IsJobAllowed(j));
        if (matchJob == 0) matchJob = droppedEquip.RecommendJobs.FirstOrDefault(j => j != 0 && droppedEquip.IsJobAllowed(j));
        r.Model.Player.JobGroup = matchJob != 0 ? matchJob : 10;

        var c = new ItemPreviewController();
        Assert.That(c.Open(r.Model, Item.Create(r.Model.Tables.Items, smartPkg.Id, 1), 1), Is.True, $"package {smartPkg.Id}");
        Assert.That(c.PackageItems.Any(e => e.Id == droppedEquip.Id), Is.True,
            $"smart-drop equip {droppedEquip.Id} from package {smartPkg.Id} must not be dropped by unfiltered CollectPackageDrops");
        Assert.That(c.UseDefaultAvatar, Is.False);
    }

    [Test]
    [GameData]
    public void ItemPreviewHudModePairsLockUnlockOnExitAndNullCursor()
    {
        var r = new Rig();
        var cursor = new MouseCursorController();
        var (rt, p) = src.Open(cursor.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, cursor, r.Model);
        host.Load();
        for (int i = 0; i < 5 && !cursor.Ready; i++) p.Tick();
        Assert.That(cursor.Ready, Is.True);

        var hud = new ItemPreviewHudMode();
        // Null cursor must not mutate Active (itempreview.cpp:933-936).
        hud.Set(true, null);
        Assert.That(hud.Active, Is.False);
        hud.Set(false, cursor);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(MouseCursorController.Hand));

        // Normal lock on key down.
        hud.Set(true, cursor);
        Assert.That((hud.Active, cursor.GetCursorType()), Is.EqualTo((true, MouseCursorController.Preview)));
        cursor.ChangeType(MouseCursorController.Hand);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(MouseCursorController.Preview), "locked while active");

        // Exit (Esc / field change / logout / HUD teardown) unlocks and restores Hand.
        hud.Exit(cursor);
        Assert.That((hud.Active, cursor.GetCursorType()), Is.EqualTo((false, MouseCursorController.Hand)));
        cursor.ChangeType(MouseCursorController.Interact);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(MouseCursorController.Interact), "cursor is unlocked after Exit");
        cursor.ChangeType(MouseCursorController.Hand);

        // Repeat Exit or Set(false) is a no-op (no double Unlock).
        hud.Exit(cursor);
        hud.Set(false, cursor);
        Assert.That((hud.Active, cursor.GetCursorType()), Is.EqualTo((false, MouseCursorController.Hand)));

        // Exit with null cursor still resets Active cleanly.
        hud.Set(true, cursor);
        Assert.That(hud.Active, Is.True);
        hud.Exit(null);
        Assert.That(hud.Active, Is.False);
        cursor.Unlock();
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>FUN_140d3e450 (itempreview.cpp:529-545) over the items that get a PC avatar, equipment and the rest: the player's own
    /// figure shows an item of the player's gender that is recommended for the job, the default figure any other. The job limit, which
    /// many weapons of another class do not have, is not asked.</summary>
    [Test]
    [GameData]
    public void TheOwnFigureShowsWhatIsRecommendedForTheJob()
    {
        var r = new Rig();
        var t = r.Model.Tables;
        var shown = ItemFunctionSweepTests.ItemIds(packs).Select(id => t.Items.Get(id))
            .Where(d => d is { DoNotPreview: 0 } && !ItemPreviewController.IsPackageItem(d) && d.FunctionName != "ItemChangeBeauty"
                && !(d.IsGemItem && d.GemSubtype == ItemPreviewController.GemPetSkinType)).ToList();
        int byLimit = 0, others = 0;
        foreach (int job in new[] { 1, 10, 50, 90 })
            foreach (int gender in new[] { 0, 1 })
            {
                r.Model.Player.JobGroup = job;
                r.Model.Player.Gender = gender;
                foreach (var d in shown.GroupBy(d => (d.Type, d.GenderLimit, d.IsJobRecommended(job), d.IsJobAllowed(job))).SelectMany(g => g.Take(3)))
                {
                    var c = new ItemPreviewController();
                    if (!c.Open(r.Model, Item.Create(t.Items, d.Id, 1), 1) || c.Avatar != ItemPreviewController.AvatarKind.Pc) continue;
                    bool own = d.IsJobRecommended(job) && d.IsGenderAllowed(gender);
                    Assert.That(c.UseDefaultAvatar, Is.EqualTo(!own), $"item {d.Id} (type {d.Type}) for job {job}, gender {gender}");
                    Assert.That(c.AvatarGender, Is.EqualTo(d.IsGenderAllowed(gender) ? gender : 1 - gender), $"item {d.Id}");
                    if (own != (d.IsJobAllowed(job) && d.IsGenderAllowed(gender))) byLimit++;
                    if (!own && !d.IsEquip) others++;
                }
            }
        TestContext.Out.WriteLine($"{DataSets.Name}: {byLimit} shown items where the job limit says otherwise, {others} on the default figure that are no equipment");
        Assert.That(byLimit, Is.GreaterThan(0), "the data has items the job limit and the recommendation disagree on");
    }

    /// <summary>ResolvePackage's split (FUN_141b48a20, uiugcitemeditdialog.cpp:2348) over every package of the data: a box limited to a
    /// job or a gender is the player's or not as a whole, only an item recommended for the job is put on the player's figure, and an item
    /// for both genders goes to the default figure with the rest when the set is another job's.</summary>
    [Test]
    [GameData]
    public void APackageDressesThePlayerInWhatIsRecommendedForTheJob()
    {
        var r = new Rig();
        var t = r.Model.Tables;
        int packages = 0, changed = 0;
        foreach (var d in ItemFunctionSweepTests.ItemIds(packs).Select(id => t.Items.Get(id)))
        {
            if (!ItemPackagePreview.IsPackageItem(d)) continue;
            foreach (var (job, gender) in new[] { (10, 0), (10, 1), (50, 0), (90, 1) })
            {
                var p = ItemPackagePreview.Resolve(t, d, gender, job, default);
                if (p == null || p.Items.Count == 0) continue;
                packages++;
                string at = $"package {d.Id} for job {job}, gender {gender}";
                if (p.UseDefault)
                {
                    bool whole = d.HasJobLimit ? !d.IsJobRecommended(job) || !d.IsGenderAllowed(gender) : d.GenderLimit == 1 - gender;
                    foreach (var e in p.Items)
                        Assert.That(e.IsJobRecommended(job) && e.GenderLimit == gender, Is.False, $"{at}: {e.Id} is the player's");
                    if (!whole && p.Items.All(e => e.GenderLimit == 2))
                        Assert.That(p.Items.Any(e => e.IsJobRecommended(job)), Is.False, $"{at}: items of both genders match each on its own");
                }
                else
                    foreach (var e in p.Items)
                        Assert.That(e.IsJobRecommended(job) && e.IsGenderAllowed(gender), Is.True, $"{at}: {e.Id} is not for the player");
                bool Limits(ItemData e) => e.IsJobAllowed(job) && e.IsGenderAllowed(gender);
                if (p.UseDefault ? p.Items.Any(Limits) : p.Items.Any(e => !Limits(e))) changed++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {packages} package previews, {changed} the job limits would dress otherwise");
        Assert.That(changed, Is.GreaterThan(0));
    }

    /// <summary>The split's rule for a whole set, on made rows: one item of another job before the player's first makes the items for both
    /// genders the other figure's, the player's own gender ends the search, and the box's limits go before the items'.</summary>
    [Test]
    public void ASetGoesToTheFigureItsItemsAreFor()
    {
        ItemData Of(int id, int genderLimit, params int[] jobs)
        {
            var d = new ItemData { Id = id, GenderLimit = genderLimit };
            foreach (int j in jobs) d.RecommendJobs.Add(j);
            return d;
        }
        string Split(ItemData box, params ItemData[] items)
        {
            var matched = new List<ItemData>();
            var others = new List<ItemData>();
            ItemPackagePreview.SplitEquips(box, items.ToList(), matched, others, 0, 10, default);
            return string.Join(",", matched.Select(d => d.Id)) + "|" + string.Join(",", others.Select(d => d.Id));
        }
        ItemData any = Of(1, 2), knight = Of(2, 2, 10), wizard = Of(3, 2, 30), male = Of(4, 0), female = Of(5, 1);
        Assert.That(Split(null, any, knight), Is.EqualTo("1,2|"));
        Assert.That(Split(null, any, wizard), Is.EqualTo("1|3"), "all for both genders: each on its own");
        Assert.That(Split(null, any, female), Is.EqualTo("|1,5"), "a set of the other gender keeps its shared items");
        Assert.That(Split(null, any, female, male), Is.EqualTo("1,4|5"), "the player's gender is in it");
        Assert.That(Split(Of(9, 1), any, male), Is.EqualTo("4|1"), "a box of the other gender");
        Assert.That(Split(Of(9, 0), any, female), Is.EqualTo("1|5"), "a box of the player's gender");
        var wizardBox = Of(9, 2, 30);
        wizardBox.JobLimit.Add(30);
        Assert.That(Split(wizardBox, any, knight), Is.EqualTo("|1,2"), "a box of another job");
    }

    [Test]
    [GameData]
    public void OppositeGenderEquipUsesDefaultOppositeGenderAvatar()
    {
        var r = new Rig();
        var femaleOnly = ItemFunctionSweepTests.ItemIds(packs)
            .Select(id => r.Model.Tables.Items.Get(id))
            .FirstOrDefault(d => d is { IsEquip: true, DoNotPreview: 0 } && !d.IsGenderAllowed(0) && d.IsGenderAllowed(1));
        Assert.That(femaleOnly, Is.Not.Null, "data set has a female-only equip item");

        // Male player previewing a female-only item -> UseDefaultAvatar=true, AvatarGender=1 (female).
        r.Model.Player.Gender = 0;
        r.Model.Player.JobGroup = 10;
        var c = new ItemPreviewController();
        Assert.That(c.Open(r.Model, Item.Create(r.Model.Tables.Items, femaleOnly.Id, 1), 1), Is.True);
        Assert.That((c.UseDefaultAvatar, c.AvatarGender), Is.EqualTo((true, 1)));

        // Female player previewing the same female-only item -> UseDefaultAvatar=false, AvatarGender=1.
        r.Model.Player.Gender = 1;
        var c2 = new ItemPreviewController();
        Assert.That(c2.Open(r.Model, Item.Create(r.Model.Tables.Items, femaleOnly.Id, 1), 1), Is.True);
        Assert.That((c2.UseDefaultAvatar, c2.AvatarGender), Is.EqualTo((false, 1)));
    }
}
