using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The gacha shop's avatar (UIShopDialog's m_spPreview, ItemPreview mode 1, uishopdialog.cpp:888; needs MS2_DATA).</summary>
[DataFixture]
public class ShopAvatarTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static UiModel NewModel() => new(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };

    // the equipment the gacha tests dress: a cap, clothes and a weapon of the shop fixture
    static readonly int[] Ids = { 11300001, 11400003, 13000003 };

    static Item Make(UiModel model, int id) => Item.Create(model.Tables.Items, id, 1);

    static ShopAvatarPreview NewPreview(UiModel model, int gender = 1)
    {
        var p = new ShopAvatarPreview(model.Tables.ItemModels) { Gender = () => gender, Now = () => 100 };
        return p;
    }

    static EquipItem Own(int id, int slot) => new() { Id = id, Uid = 900 + slot, Slot = (EquipSlot)slot };

    /// <summary>The ids of the items a preview can show on the avatar, from the fixture's.</summary>
    static List<Item> Dressable(UiModel model, ShopAvatarPreview p) =>
        Ids.Select(i => Make(model, i)).Where(i => i?.Data != null && p.IsDressed(i.Data) && i.Data.IsGenderAllowed(1)).ToList();

    [Test]
    [GameData]
    public void InitWithItemsKeepsThePreviewableItemsWithOwnUids()
    {
        Packs();
        var model = NewModel();
        var p = NewPreview(model);
        var items = Dressable(model, p);
        Assert.That(items, Is.Not.Empty, "the data has dressable items");
        int changed = 0;
        p.Changed += () => changed++;
        var expired = Make(model, items[0].ItemId); expired.ExpiryTime = 50;         // before Now (100)
        var future = Make(model, items[0].ItemId); future.ExpiryTime = 500;
        p.InitWithItems(new[] { expired, future });
        Assert.That(p.Items.Select(i => i.ExpiryTime), Is.EqualTo(new long[] { 500 }), "an expired item is left out");
        Assert.That(changed, Is.EqualTo(1));

        p.InitWithItems(items);
        Assert.That(p.Items.Select(i => i.ItemId), Is.EqualTo(items.Select(i => i.ItemId)));
        Assert.That(p.Items.Select(i => i.Uid).Distinct().Count(), Is.EqualTo(items.Count), "each preview item has its own uid");
        Assert.That(p.Items.All(i => i.Uid != 0 && !ReferenceEquals(i, items[0])), Is.True, "copies (CItem::Clone)");

        var noPreview = Make(model, items[0].ItemId);
        noPreview.Data.DoNotPreview = 1;
        try { p.InitWithItems(new[] { noPreview }); Assert.That(p.Items, Is.Empty, "doNotPreview"); }
        finally { noPreview.Data.DoNotPreview = 0; }
    }

    [Test]
    [GameData]
    public void TryOnReplacesTheItemOfTheSameSlotAndRefusesAWornItem()
    {
        Packs();
        var model = NewModel();
        var p = NewPreview(model);
        var items = Dressable(model, p);
        var first = items[0];
        Assert.That(p.TryOnItem(first), Is.True);
        Assert.That(p.IsItemWorn(first), Is.True);
        Assert.That(p.TryOnItem(first), Is.False, "IsItemWorn (@0x140d3fda0): the same id is not put on twice");
        Assert.That(p.Items, Has.Count.EqualTo(1));
        // another item of the same slot (a copy with another id and the same model slot) leaves the list's item
        var other = items.FirstOrDefault(i => i.ItemId != first.ItemId && p.SlotOf(i.Data) == p.SlotOf(first.Data));
        if (other != null)
        {
            Assert.That(p.TryOnItem(other), Is.True);
            Assert.That(p.Items.Select(i => i.ItemId), Is.EqualTo(new[] { other.ItemId }), "AddWornItem replaces the slot's item");
        }
    }

    /// <summary>Items of one slot the avatar can wear, the first ones of the caps' ids.</summary>
    static List<Item> OfOneSlot(UiModel model, ShopAvatarPreview p, int count)
    {
        var found = new List<Item>();
        for (int id = 11300001; id < 11301000 && found.Count < count; id++)
            if (Make(model, id) is { Data: { } d } item && p.IsDressed(d) && d.IsGenderAllowed(1) && p.SlotOf(d) != 0
                && (found.Count == 0 || p.SlotOf(d) == p.SlotOf(found[0].Data))) found.Add(item);
        Assert.That(found, Has.Count.EqualTo(count), "the data has caps to change between");
        return found;
    }

    [Test]
    [GameData]
    public void TheGlobalListKeepsTheEarlierItemOfASlotButTheAvatarWearsTheLast()
    {
        Packs();
        var model = NewModel();
        var p = NewPreview(model);
        p.KeepsEarlierItems = true;
        var caps = OfOneSlot(model, p, 3);
        var own = new List<EquipItem> { Own(111, p.SlotOf(caps[0].Data)) };
        int[] List() => p.Items.Select(i => i.ItemId).ToArray();
        int[] Worn() => p.Dress(own, null).Select(e => e.Id).ToArray();

        foreach (var cap in caps) Assert.That(p.TryOnItem(cap), Is.True);
        Assert.That(List(), Is.EqualTo(caps.Select(i => i.ItemId)), "TryOnItem only adds to the list");
        Assert.That(Worn(), Is.EqualTo(new[] { caps[2].ItemId }), "one item on a slot: the last");
        Assert.That(p.TryOnItem(caps[0]), Is.False, "IsItemWorn: the earlier item is still in the list");
        Assert.That(Worn(), Is.EqualTo(new[] { caps[2].ItemId }));

        // OnUnEquip of an equipment item: the slot goes back to the player's own, not to the item before
        Assert.That(p.Unequip(p.Items[^1].Uid, out bool newAvatar), Is.True);
        Assert.That(newAvatar, Is.False);
        Assert.That(List(), Is.EqualTo(new[] { caps[0].ItemId, caps[1].ItemId }));
        Assert.That(Worn(), Is.EqualTo(new[] { 111 }));

        p.ShowMyEquip();
        Assert.That(p.TryOnItem(caps[0]), Is.True, "an empty list takes it again");
        Assert.That(Worn(), Is.EqualTo(new[] { caps[0].ItemId }));

        // a new avatar puts the whole list on, one after the other
        p.InitWithItems(caps);
        Assert.That(List(), Is.EqualTo(caps.Select(i => i.ItemId)));
        Assert.That(Worn(), Is.EqualTo(new[] { caps[2].ItemId }));

        // the Korean list: the item of the slot is replaced, and can be put on again
        var korean = NewPreview(model);
        Assert.That(korean.TryOnItem(caps[0]) && korean.TryOnItem(caps[1]), Is.True);
        Assert.That(korean.Items.Select(i => i.ItemId), Is.EqualTo(new[] { caps[1].ItemId }));
        Assert.That(korean.TryOnItem(caps[0]), Is.True);
    }

    [TestCase(0, false)]
    [TestCase(2, true)]
    [GameData]
    public void TheShopsAvatarKeepsEarlierItemsOnTheGlobalDataOnly(int region, bool keeps)
    {
        Packs();
        var (_, c) = LoadGacha(NewModel(), true, region);
        Assert.That(c.Preview.KeepsEarlierItems, Is.EqualTo(keeps));
        c.Close();
    }

    [Test]
    [GameData]
    public void DressPutsThePreviewItemsOverTheOwnItemsOfTheSlotsTheyCover()
    {
        Packs();
        var model = NewModel();
        var p = NewPreview(model);
        var items = Dressable(model, p);
        var item = items[0];
        var covered = model.Tables.ItemModels.ForItem(item.Data).SlotTypes.Select(t => t == 0x13 ? 5 : t).ToList();
        int free = Enumerable.Range(1, 60).First(s => !covered.Contains(s));
        var own = new List<EquipItem> { Own(111, covered[0]), Own(222, free) };

        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 111, 222 }), "nothing worn: the player's own items");
        p.TryOnItem(item);
        var worn = p.Dress(own, null);
        Assert.That(worn.Select(e => e.Id), Is.EqualTo(new[] { 222, item.ItemId }), "the covered slot's own item is off, the preview item is on");
        Assert.That(worn.Last().Uid, Is.EqualTo(p.Items[0].Uid));
        Assert.That(worn.Last().Slot, Is.EqualTo((EquipSlot)p.Items[0].Slot));

        p.ShowMyEquip();                                                                 // onClickShowMyEquip
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 111, 222 }));
        p.TryOnItem(item);
        p.ResetAvatarOutfit();                                                           // onClickUnequipAll
        Assert.That(p.Items, Is.Empty);
        p.ShowMyEquip();
        p.TryOnItem(item);
        Assert.That(p.Unequip(p.Items[0].Uid), Is.True);                                 // OnUnEquip
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 111, 222 }), "the own item shows again");
        Assert.That(p.Unequip(12345), Is.False);
    }

    [Test]
    [GameData]
    public void UnequipAllLeavesTheSlotsThePreviewCoveredBareUntilShowMyEquip()
    {
        // onClickUnequipAll -> ResetAvatarOutfit -> UIAvatarPC::ClearPreview (uiavatarbase.cpp:1214) -> Equipment::ClearPreview
        // (customize.cpp:1315): the preview items come off, the own items they had taken off stay off. onClickShowMyEquip -> RestoreAll
        // (customize.cpp:1753) puts them back.
        Packs();
        var model = NewModel();
        var p = NewPreview(model);
        var item = Dressable(model, p)[0];
        var covered = model.Tables.ItemModels.ForItem(item.Data).SlotTypes.Select(t => t == 0x13 ? 5 : t).ToList();
        int free = Enumerable.Range(1, 60).First(s => !covered.Contains(s));
        var own = new List<EquipItem> { Own(111, covered[0]), Own(222, free) };

        p.TryOnItem(item);
        p.ResetAvatarOutfit();
        Assert.That(p.Items, Is.Empty);
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 222 }), "Unequip All: the covered slot stays bare");
        Assert.That(p.BareSlots, Is.EquivalentTo(covered));

        p.TryOnItem(item);                                                               // a new try-on dresses the bare slot again
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 222, item.ItemId }));
        p.Unequip(p.Items[0].Uid);
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 222 }), "still bare: only RestoreAll brings the own item back");

        p.ShowMyEquip();
        Assert.That(p.BareSlots, Is.Empty);
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 111, 222 }), "Show My Equip: the own items again");

        p.TryOnItem(item);
        p.ResetAvatarOutfit();
        p.InitWithItems(null);                                                           // CreatePcAvatar: a new copy of the player
        Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 111, 222 }), "a new avatar starts from the own look");
    }

    [Test]
    [GameData]
    public void ResetAndShowMyEquipResetTheCamera()
    {
        // The start angle is the client's read-back of the field facing (GitHub issue #14): see AvatarControl.PlayerStartZ
        // ResetAvatarOutfit (@0x140d3f9a0) and FUN_140d3fa30 (@0x140d3fa30) end in ResetCamera (@0x140d3e130)
        Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        c.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        c.OnCallback("OnAvatarMouseMove", new object[] { 40, 20, 1 });
        var turned = c.Avatar.Angle;
        Assert.That(turned, Is.Not.EqualTo((0f, 0f, AvatarControl.PlayerStartZ)));
        int resets = 0, turns = 0;
        c.Avatar.CameraReset += () => resets++;
        c.Avatar.Turned += () => turns++;
        c.OnCallback("onClickUnequipAll", Array.Empty<object>());
        Assert.That(c.Avatar.Angle, Is.EqualTo((0f, 0f, AvatarControl.PlayerStartZ)), "the angle is back at the start");
        Assert.That((resets, turns), Is.EqualTo((1, 1)));
        c.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        c.OnCallback("OnAvatarMouseMove", new object[] { 40, 20, 1 });
        c.OnCallback("onClickShowMyEquip", Array.Empty<object>());
        Assert.That(c.Avatar.Angle, Is.EqualTo((0f, 0f, AvatarControl.PlayerStartZ)));
        Assert.That(resets, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void ASecondLoadOfTheDialogKeepsItsPreviewAndACloseDropsIt()
    {
        // uishopdialog.cpp:888 makes the preview only while m_spPreview is 0; the render target never outlives the dialog (vfunc_26)
        Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        var preview = c.Preview;
        var avatar = c.Avatar;
        Assert.That(preview, Is.Not.Null);
        c.OnLoadComplete();
        Assert.That(c.Preview, Is.SameAs(preview), "no second preview over the first");
        Assert.That(c.Avatar, Is.SameAs(avatar));

        c.CloseAvatar();                                                                 // the host took the movie away: no Close
        Assert.That(c.Preview, Is.Null);
        Assert.That(c.Avatar, Is.Null);
        Assert.That(c.PreviewIconSlots, Is.Empty);
        int turned = 0;
        avatar.Turned += () => turned++;
        preview.TryOnItem(Dressable(model, preview)[0]);                                 // the old preview no longer reaches the controller
        c.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        Assert.That(turned, Is.Zero);
        Assert.That(c.PreviewIconSlots, Is.Empty, "the dropped preview adds no icons");

        c.OnLoadComplete();
        Assert.That(c.Preview, Is.Not.Null.And.Not.SameAs(preview), "a new dialog load makes a new preview");
        Assert.That(c.Avatar, Is.Not.SameAs(avatar));
    }

    [Test]
    [GameData]
    public void AnItemNoPreviewItemCanBeMadeOfStillGetsItsIconAndLeavesTheAvatarAlone()
    {
        // TryOnItem (@0x140d3f400) returns true after the IsItemWorn check even when CreatePreviewItem gives null (itempreview.cpp:685-720)
        Packs();
        var model = NewModel();
        var p = NewPreview(model);
        var item = Dressable(model, p)[0];
        var own = new List<EquipItem> { Own(111, 3) };
        string fn = item.Data.FunctionName;
        try
        {
            item.Data.FunctionName = "ItemChangeBeauty";                                 // CreatePreviewItem's coupon branch: no table here, null
            Assert.That(p.TryOnItem(item, out var shown), Is.True);
            Assert.That(shown, Is.SameAs(item), "the product's own icon");
            Assert.That(p.Items, Is.Empty);
            Assert.That(p.Dress(own, null).Select(e => e.Id), Is.EqualTo(new[] { 111 }));
        }
        finally { item.Data.FunctionName = fn; }
    }

    [Test]
    [GameData]
    public void AnItemWithNoModelSlotIsListedButNotDressed()
    {
        var packs = Packs();
        var model = NewModel();
        var p = NewPreview(model);
        // an emotion item (ApplyItemToAvatar's emotion branch, the data set's own test): the icon only
        var d = ItemFunctionSweepTests.ItemIds(packs).Select(model.Tables.Items.Get).First(i => i != null && i.IsEmotionItem && i.IsGenderAllowed(1));
        Assert.That(p.IsDressed(d), Is.False);
        p.InitWithItem(Make(model, d.Id));
        Assert.That(p.Dress(new[] { Own(1, 3) }, null).Select(e => e.Id), Is.EqualTo(new[] { 1 }));
    }

    [TestCase(false, false, 5)]
    [TestCase(true, false, 5)]
    [TestCase(false, true, 4)]
    [TestCase(true, true, 4)]
    public void TheHandSlotOfADualWieldItemFollowsTheIconsHeld(bool slot4Taken, bool slot5Taken, int expected)
    {
        // GetHandSlot (@0x140e2a7e0): both free 5; only 4 free 4; only 5 free 5; both held: m_70 (0 in the shop) is not 4, so 4
        var d = new ItemData { Type = 1, Subtype = 0x1f };
        Assert.That(ShopAvatarPreview.HandSlot(d, slot4Taken, slot5Taken, 0), Is.EqualTo(expected));
        Assert.That(ShopAvatarPreview.HandSlot(new ItemData { Type = 1, Subtype = 3 }, false, false, 0), Is.Zero, "not dual-wield");
        Assert.That(ShopAvatarPreview.HandSlot(d, true, true, 4), Is.EqualTo(5));
    }

    // ---- the dialog ----------------------------------------------------------------------------------------------------------

    static ShopProduct[] MainProducts() => Ids.Select((id, n) => new ShopProduct
    {
        Serial = 1 + n, ItemId = id, Rarity = 1, Price = 1000, OriginalPrice = 1000, Count = 1, Categories = "CP", MainItem = true,
    }).ToArray();

    /// <summary>
    /// PreviewGachaItem of an action product (uishopdialog.cpp:3464-3470: FUN_141b487f0 refuses it an action list, so InitWithItem):
    /// the avatar plays ApplyItemToAvatar's branch for it (itempreview.cpp:604-612): a skill item glides, an emotion item its
    /// emotion skill, an instrument item its instrument, a ride item its ridee. Show My Equip ends it (the list cleared, ReapplyPose).
    /// </summary>
    [Test]
    [GameData]
    public void AGachaActionProductPlaysItsActionOnTheAvatar()
    {
        var packs = Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, false);
        bool Usable(ItemData d) => d.DoNotPreview == 0 && d.IsGenderAllowed(0) && d.IsGenderAllowed(1);
        var all = ItemFunctionSweepTests.ItemIds(packs).Select(model.Tables.Items.Get).Where(d => d != null && Usable(d)).ToList();
        var picks = new List<(string Kind, ItemData Data, Func<ItemPreviewAction, bool> Plays)>();
        if (all.FirstOrDefault(d => d.IsSkillItem && d.GlideItemId > 0) is { } glide)
            picks.Add(("glide", glide, a => a.Glide && a.GlideItemId == glide.GlideItemId));
        if (all.FirstOrDefault(d => d.IsEmotionItem && model.Tables.Skills.GetSkillData((uint)d.SkillId) != null) is { } emotion)
            picks.Add(("emotion", emotion, a => a.Emotion != null && a.Emotion.Id == (uint)emotion.SkillId));
        if (all.FirstOrDefault(d => ItemPreviewCamera.IsInstrumentItem(d) && model.Tables.Instruments.FindInstrument(d.InstrumentId) != null) is { } instrument)
            picks.Add(("instrument", instrument, a => a.Instrument?.Id == instrument.InstrumentId && a.InstrumentItemId == instrument.Id));
        if (all.FirstOrDefault(d => d.IsRideItem && d.RideeId > 0) is { } ride)
            picks.Add(("ride", ride, a => a.RideItemId == ride.Id && a.RideId == ride.RideeId));
        Assert.That(picks.Select(p => p.Kind), Is.SupersetOf(new[] { "emotion", "ride" }), "the data has action items");
        TestContext.Out.WriteLine("action products: " + string.Join(", ", picks.Select(p => $"{p.Kind} {p.Data.Id}")));
        c.ReadProducts(picks.Select((p, n) => new ShopProduct
        {
            Serial = 101 + n, ItemId = p.Data.Id, Rarity = 1, Price = 1000, OriginalPrice = 1000, Count = 1, Categories = "CP",
        }).ToArray());
        for (int i = 0; i < 5; i++) h.Player.Tick();
        for (int n = 0; n < picks.Count; n++)
        {
            var (kind, data, plays) = picks[n];
            Assert.That(ItemPreviewController.ShowsActionList(data), Is.False, kind + ": FUN_141b487f0 takes the InitWithItem path");
            var row = h.Obj(("serialID", 101 + n), ("productType", 0), ("itemID", data.Id));
            Assert.That(c.OnCallback("OnUsePreview", new object[] { row }), Is.True);
            Assert.That(c.Preview.Items.Select(i => i.ItemId), Is.EqualTo(new[] { data.Id }), kind + ": InitWithItem, the list is the one item");
            Assert.That(c.PreviewAction, Is.Not.Null, kind + ": the avatar plays the item's action");
            Assert.That(plays(c.PreviewAction), Is.True, kind + ": ApplyItemToAvatar's branch of the item");
        }
        c.OnCallback("onClickShowMyEquip", Array.Empty<object>());
        Assert.That(c.PreviewAction, Is.Null, "Show My Equip: no action");
        Assert.That(h.RT.Errors, Is.Empty, string.Join("; ", h.RT.Errors));
    }

    [Test]
    [GameData]
    public void EveryTombFishingOrSwimGemProductTakesInitWithItemAndPlaysItsGem()
    {
        // PreviewGachaItem (uishopdialog.cpp:3448-3478): a gem of subtype 5, 8 or 6 goes to InitWithItem (FUN_141b487f0 false);
        // CreatePreviewItem (itempreview.cpp:226-241) makes its gem (CreateGem(subtype, Param1)) and ApplyItemToAvatar's gem branch
        // (:613-620) puts it on the avatar (FUN_1418bc110 -> AvatarPC::EquipItem)
        var packs = Packs();
        var model = NewModel();
        var p = new ShopAvatarPreview(model.Tables.ItemModels, model.Tables) { Gender = () => 1, Job = () => 10, Now = () => 100 };
        var rods = FishingRods.Load(packs);
        var tombs = TombGems.Load(packs);
        var swims = SwimGems.Load(packs);
        var gems = ItemFunctionSweepTests.ItemIds(packs).Select(model.Tables.Items.Get)
            .Where(d => d is { IsGemItem: true, GemSubtype: 5 or 8 or 6 }).ToList();
        var counts = new SortedDictionary<int, int> { [5] = 0, [6] = 0, [8] = 0 };
        int rodRows = 0, tombRows = 0, swimRows = 0;
        var failed = new List<string>();
        foreach (var d in gems)
        {
            if (ItemPreviewController.ShowsActionList(d)) { failed.Add($"{d.Id}: takes the TryOnItem path"); continue; }
            p.InitWithItem(Item.Create(model.Tables.Items, d.Id, 1));
            var shown = p.ActionItem;
            var a = shown == null ? null : p.ActionOf(shown);
            if (a == null) { failed.Add($"{d.Id}: no action"); continue; }
            if (a.GemKind != d.GemSubtype || a.GemItemId != d.Id || a.GemDataId != d.GemParam) { failed.Add($"{d.Id}: gem {a.GemKind}/{a.GemItemId}/{a.GemDataId}"); continue; }
            if (shown.Record is not { } rec || rec.GemType != d.GemSubtype || rec.GemId != d.GemParam) { failed.Add($"{d.Id}: CreateGem"); continue; }
            if (p.Dress(new List<EquipItem>(), null).Count != 0) { failed.Add($"{d.Id}: a gem is dressed"); continue; }
            counts[d.GemSubtype]++;
            if (d.GemSubtype == FishingRods.GemType && rods.FindForGem(a.GemDataId) != null) rodRows++;
            if (d.GemSubtype == TombGems.GemType && tombs.Find(a.GemDataId) != null) tombRows++;
            if (d.GemSubtype == SwimGems.GemType && swims.Find(a.GemDataId) != null) swimRows++;
        }
        TestContext.Out.WriteLine($"gems {gems.Count}: tomb(5) {counts[5]} ({tombRows} with a tomb row), swim(6) {counts[6]} ({swimRows} with a swim row), "
            + $"fishing(8) {counts[8]} ({rodRows} with a fishingrod row)");
        // every fishing gem's data id names a rod (KMS: the rod's code; GMS2: an itemgemproperty_fishing row)
        Assert.That(rodRows, Is.EqualTo(counts[8]), "fishing gems with a rod");
        foreach (var f in failed.Take(20)) TestContext.Out.WriteLine("  " + f);
        Assert.That(failed, Is.Empty);
        Assert.That(gems, Is.Not.Empty, "the data has tomb, fishing or swim gems");

        // through the dialog: one product of each kind, the preview button
        var (h, c) = LoadGacha(model, false);
        var picks = counts.Keys.Select(k => gems.FirstOrDefault(d => d.GemSubtype == k && d.DoNotPreview == 0)).Where(d => d != null).ToList();
        c.ReadProducts(picks.Select((d, n) => new ShopProduct
        {
            Serial = 201 + n, ItemId = d.Id, Rarity = 1, Price = 1000, OriginalPrice = 1000, Count = 1, Categories = "CP",
        }).ToArray());
        for (int i = 0; i < 5; i++) h.Player.Tick();
        for (int n = 0; n < picks.Count; n++)
        {
            var row = h.Obj(("serialID", 201 + n), ("productType", 0), ("itemID", picks[n].Id));
            Assert.That(c.OnCallback("OnUsePreview", new object[] { row }), Is.True);
            Assert.That(c.Preview.Items.Select(i => i.ItemId), Is.EqualTo(new[] { picks[n].Id }), picks[n].Id + ": InitWithItem");
            Assert.That(c.PreviewAction?.GemKind, Is.EqualTo(picks[n].GemSubtype), picks[n].Id + ": the gem branch");
        }
        c.OnCallback("onClickShowMyEquip", Array.Empty<object>());
        Assert.That(c.PreviewAction, Is.Null, "Show My Equip: no gem");
        Assert.That(h.RT.Errors, Is.Empty, string.Join("; ", h.RT.Errors));
    }

    [Test]
    [GameData]
    public void EveryPackageProductDressesItsItemsOrPlaysItsActionItem()
    {
        // TryOnItem (itempreview.cpp:685-720) resolves a package (ResolvePackage); ApplyItemToAvatar's package branch (:622-631)
        // dresses its items (FUN_1418bb2a0 -> FUN_1418bb3f0) and plays its action item (ApplyToPCAvatar(m_spPackageData))
        var packs = Packs();
        var model = NewModel();
        var p = new ShopAvatarPreview(model.Tables.ItemModels, model.Tables) { Gender = () => 1, Job = () => 10, Now = () => 100 };
        var own = new List<EquipItem> { Own(111, 3), Own(112, 4) };
        int packagesSeen = 0, empty = 0, dressedOnly = 0, actionOnly = 0, both = 0, nothingShown = 0;
        var failed = new List<string>();
        foreach (var d in ItemFunctionSweepTests.ItemIds(packs).Select(model.Tables.Items.Get))
        {
            if (d == null || !ItemPackagePreview.IsPackageItem(d)) continue;
            packagesSeen++;
            var resolved = ItemPackagePreview.Resolve(model.Tables, d, 1, 10, default);
            p.ShowMyEquip();
            if (!p.TryOnItem(Item.Create(model.Tables.Items, d.Id, 1), out var shown)) { failed.Add($"{d.Id}: refused"); continue; }
            if (resolved == null) { empty++; continue; }
            var want = resolved.Items.Where(p.IsDressed).GroupBy(i => p.SlotOf(i)).Select(g => g.Last().Id).OrderBy(i => i).ToList();
            var worn = p.Dress(own, null).Select(e => e.Id).Where(i => i != 111 && i != 112).OrderBy(i => i).ToList();
            if (!worn.SequenceEqual(want)) { failed.Add($"{d.Id}: dressed [{string.Join(",", worn)}] want [{string.Join(",", want)}]"); continue; }
            var a = p.ActionItem == null ? null : p.ActionOf(p.ActionItem);
            if (resolved.PackageData != null && (a == null || !Hud.ItemPreviewAction.IsAction(resolved.PackageData)))
            { failed.Add($"{d.Id}: action item {resolved.PackageData.Id} not played"); continue; }
            if (resolved.PackageData == null && a != null) { failed.Add($"{d.Id}: an action with no action item"); continue; }
            bool dresses = want.Count > 0, acts = a != null;
            if (dresses && acts) both++; else if (dresses) dressedOnly++; else if (acts) actionOnly++; else nothingShown++;
        }
        TestContext.Out.WriteLine($"packages {packagesSeen}: no drops {empty}, dressed {dressedOnly}, action {actionOnly}, dressed + action {both}, neither {nothingShown}");
        foreach (var f in failed.Take(20)) TestContext.Out.WriteLine("  " + f);
        Assert.That(failed, Is.Empty);
        Assert.That(dressedOnly + both, Is.GreaterThan(0), "the data has packages of equipment");
    }

    static (UiHost, ShopController) LoadGacha(UiModel model, bool main, int region = 0)
    {
        int shopId = model.Tables.GachaBoxes.ShopIds().First();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()), ItemCount = (_, _) => 5, Region = () => region };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        c.ReadShopInfo(new ShopInfo { NpcId = 0, ShopId = shopId, ShopType = 4, ProductCount = 3, TabShopId = 5, Icon = "" });
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var products = MainProducts();
        if (!main) foreach (var pr in products) pr.MainItem = false;
        c.ReadProducts(products);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        return (h, c);
    }

    [Test]
    [GameData]
    public void TheGachaDialogMakesItsPreviewAndAvatarAndTheMouseCallsTurnIt()
    {
        Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        Assert.That(c.Preview, Is.Not.Null, "uishopdialog.cpp:888: new ItemPreview(pMyPC, this, 1)");
        Assert.That(c.Avatar, Is.Not.Null);
        var before = c.Avatar.Angle;
        Assert.That(c.OnCallback("OnAvatarMouseDown", new object[] { 1 }), Is.True);
        Assert.That(c.OnCallback("OnAvatarMouseMove", new object[] { 20, 0, 1 }), Is.True);
        Assert.That(c.Avatar.Angle, Is.Not.EqualTo(before), "a drag with the right button turns the avatar");
        int zooms = 0;
        c.Avatar.Zoom += _ => zooms++;
        Assert.That(c.OnCallback("OnAvatarMouseWheel", new object[] { 1 }), Is.True);
        Assert.That(zooms, Is.EqualTo(1));
        Assert.That(h.RT.Errors, Is.Empty);

        c.Close();
        Assert.That(c.Preview, Is.Null);
        Assert.That(c.Avatar, Is.Null, "the avatar goes with the dialog");
        Assert.That(c.OnCallback("OnAvatarMouseWheel", new object[] { 1 }), Is.False, "no avatar: the call is not the dialog's");
    }

    [Test]
    [GameData]
    public void TheGachaPoseButtonsPlayAPoseAndTurnTheAvatarBack()
    {
        Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        var a = c.Avatar;
        Assert.That(a, Is.Not.Null);
        var poses = new List<int>();
        a.PoseChanged += poses.Add;
        c.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        c.OnCallback("OnAvatarMouseMove", new object[] { 40, 0, 1 });
        Assert.That(a.Angle.Z, Is.Not.EqualTo(AvatarControl.PlayerStartZ).Within(1e-3));
        var list = h.FindNamed("m_actionList");
        Assert.That(list?.IsVisible, Is.True, "shown with the avatar and no preview item");
        Assert.That(list, Is.Not.Null, "ShopDialogGacha.initAvatarData: buildActionList(m_actionList)");
        var p = h.Player;
        foreach (var (name, index) in new[] { ("m_pose03", 2), ("m_pose02", 1) })
        {
            var button = h.FindNamed(name, list);
            Assert.That(button, Is.Not.Null, name);
            var b = button.GetBounds(null);
            p.MouseMove(b.X + b.W / 2, b.Y + b.H / 2);
            p.MouseButton(true);
            p.MouseButton(false);
            for (int i = 0; i < 3; i++) p.Tick();
            Assert.That(poses.LastOrDefault(-1), Is.EqualTo(index), "OnAvatarClickPose from " + name);
        }
        Assert.That((a.Pose, a.Angle), Is.EqualTo((1, (0f, 0f, AvatarControl.PlayerStartZ))), "UIAvatarPC::SetPose: the PC preset again");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// UIShopDialog::vfunc_o178_1 (@0x141af7e10, uishopdialog.cpp:1396) gives the movie showActionList when a new avatar has loaded:
    /// InitWithItem, InitWithItems (Show Main Items, RefreshCategories) and FUN_140d3fac0's rebuild for a non-equipment item
    /// (itempreview.cpp:752), never on TryOnItem. Its data is GetPreviewData (itempreview.cpp:258): m_spData, the item InitWithItem or
    /// TryOnItem was last given, which InitWithItems leaves as it was. So an outfit tried on over a ride keeps the pose list hidden
    /// while the ride is on; taking the ride off, or Show Main Items, brings it back; Show Main Items right after the ride does not.
    /// </summary>
    [Test]
    [GameData]
    public void ThePoseListFollowsTheNewAvatarNotATryOn()
    {
        var packs = Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        var preview = c.Preview;
        var all = ItemFunctionSweepTests.ItemIds(packs).Select(model.Tables.Items.Get)
            .Where(d => d != null && d.DoNotPreview == 0 && d.IsGenderAllowed(0) && d.IsGenderAllowed(1)).ToList();
        var ride = all.FirstOrDefault(d => d.IsRideItem && d.RideeId > 0);
        Assert.That(ride, Is.Not.Null, "the data has a ride item");
        var outfit = Dressable(model, preview)[0];
        int outfitSerial = Array.IndexOf(Ids, outfit.ItemId) + 1;
        c.ReadProducts(MainProducts().Append(new ShopProduct
        {
            Serial = 101, ItemId = ride.Id, Rarity = 1, Price = 1000, OriginalPrice = 1000, Count = 1, Categories = "CP",
        }).ToArray());
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var list = h.FindNamed("m_actionList");
        Assert.That(list, Is.Not.Null);
        bool Shown()
        {
            for (int i = 0; i < 3; i++) h.Player.Tick();
            return list.IsVisible;
        }
        void Use(int serial, int id) =>
            Assert.That(c.OnCallback("OnUsePreview", new object[] { h.Obj(("serialID", serial), ("productType", 0), ("itemID", id)) }), Is.True);
        Assert.That(Shown(), Is.True, "the avatar with no preview item");

        Use(101, ride.Id);
        Assert.That(Shown(), Is.False, "InitWithItem of a ride: a new avatar without the list");
        int rideSlot = c.PreviewIconSlots.Single();
        long rideUid = preview.Items.Single().Uid;
        Use(outfitSerial, outfit.ItemId);
        Assert.That(preview.Items.Select(i => i.ItemId), Is.EquivalentTo(new[] { ride.Id, outfit.ItemId }), "TryOnItem over the ride");
        Assert.That(Shown(), Is.False, "TryOnItem keeps the avatar: no initAvatarData while the ride is on");

        Assert.That(c.OnCallback("OnUnEquip", new object[] { rideSlot.ToString(), h.Obj(("itemGUID", rideUid.ToString())) }), Is.True);
        Assert.That(preview.Items.Select(i => i.ItemId), Is.EqualTo(new[] { outfit.ItemId }));
        Assert.That(Shown(), Is.True, "the ride off: FUN_140d3fac0 makes a new avatar, the preview data is the outfit");

        Use(101, ride.Id);
        Use(outfitSerial, outfit.ItemId);
        Assert.That(Shown(), Is.False);
        c.OnCallback("onClickShowMainItems", Array.Empty<object>());
        Assert.That(Shown(), Is.True, "Show Main Items: InitWithItems makes a new avatar, the preview data is the outfit");

        Use(101, ride.Id);
        Assert.That(Shown(), Is.False);
        c.OnCallback("onClickShowMainItems", Array.Empty<object>());
        Assert.That(preview.PreviewData?.Id, Is.EqualTo(ride.Id), "InitWithItems leaves m_spData");
        Assert.That(Shown(), Is.False, "Show Main Items right after the ride: GetPreviewData is still the ride");
        Assert.That(h.RT.Errors, Is.Empty, string.Join("; ", h.RT.Errors));
    }

    /// <summary>ApplyItemToAvatar's emotion and instrument branches (itempreview.cpp:604-612) take the items the data set's own tests
    /// name: a GMS2 emotion item is type 2 subtype 14 with an empty slot model (slot type 0), and is not dressed.</summary>
    [Test]
    [GameData]
    public void AnEmotionOrInstrumentItemIsNotDressedOnEitherDataSet()
    {
        var packs = Packs();
        var model = NewModel();
        var preview = NewPreview(model);
        var all = ItemFunctionSweepTests.ItemIds(packs).Select(model.Tables.Items.Get).Where(d => d != null).ToList();
        var emotions = all.Where(d => d.IsEmotionItem).ToList();
        var instruments = all.Where(Hud.ItemPreviewCamera.IsInstrumentItem).ToList();
        Assert.That(emotions, Is.Not.Empty);
        Assert.That(instruments, Is.Not.Empty);
        Assert.That(emotions.Where(preview.IsDressed).Select(d => d.Id), Is.Empty, "emotion items dressed");
        Assert.That(instruments.Where(preview.IsDressed).Select(d => d.Id), Is.Empty, "instrument items dressed");

        var emotion = emotions.First(d => d.IsGenderAllowed(1));
        preview.InitWithItem(Make(model, emotion.Id));
        var dressed = preview.Dress(new List<EquipItem>(), _ => default);
        Assert.That(dressed.Select(e => (int)e.Slot), Has.No.Member(0), "no slot 0 item from an emotion item");
    }

    [Test]
    [GameData]
    public void TheMainItemsAreTheAvatarsFirstOutfitAndTheButtonsChangeIt()
    {
        Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        var preview = c.Preview;
        var dressable = Dressable(model, preview);
        int changed = 0;
        preview.Changed += () => changed++;
        c.OnCallback("onClickShowMainItems", Array.Empty<object>());                      // RefreshCategories: InitWithItems
        Assert.That(changed, Is.GreaterThan(0));
        Assert.That(preview.Items.Select(i => i.ItemId), Is.SubsetOf(Ids));
        Assert.That(preview.Items.Select(i => i.ItemId), Is.EquivalentTo(dressable.Select(i => i.ItemId)), "the main items the avatar can wear");

        c.OnCallback("onClickUnequipAll", Array.Empty<object>());
        Assert.That(preview.Items, Is.Empty);
        Assert.That(c.PreviewIconSlots, Is.Empty);

        // PreviewGachaItem: a try-on adds the item, and its icon, once
        var item = dressable[0];
        int serial = Array.FindIndex(Ids, i => i == item.ItemId) + 1;
        var row = h.Obj(("serialID", serial), ("productType", 0), ("itemID", item.ItemId));
        Assert.That(c.OnCallback("OnUsePreview", new object[] { row }), Is.True);
        Assert.That(preview.Items.Select(i => i.ItemId), Is.EqualTo(new[] { item.ItemId }));
        Assert.That(c.PreviewIconSlots, Has.Count.EqualTo(1), "AddPreviewIcon: the item's icon in m_equipContainer");
        int clipChildren = (int)Rt.ToNumber(h.Get(h.Get(c.ShopView, "m_equipContainer"), "numChildren"));
        Assert.That(clipChildren, Is.EqualTo(1), "the movie's container holds the icon");
        Assert.That(c.OnCallback("OnUsePreview", new object[] { row }), Is.True);
        Assert.That(preview.Items, Has.Count.EqualTo(1), "the same item is not put on twice");
        Assert.That(c.PreviewIconSlots, Has.Count.EqualTo(1));

        // OnUnEquip: off the avatar and the container
        int slot = c.PreviewIconSlots.First();
        Assert.That(c.OnCallback("OnUnEquip", new object[] { slot.ToString(), h.Obj(("itemGUID", preview.Items[0].Uid.ToString())) }), Is.True);
        Assert.That(preview.Items, Is.Empty);
        Assert.That(c.PreviewIconSlots, Is.Empty);
        Assert.That((int)Rt.ToNumber(h.Get(h.Get(c.ShopView, "m_equipContainer"), "numChildren")), Is.Zero);

        c.OnCallback("OnUsePreview", new object[] { row });
        c.OnCallback("onClickShowMyEquip", Array.Empty<object>());
        Assert.That(preview.Items, Is.Empty);
        Assert.That(c.PreviewIconSlots, Is.Empty);
        Assert.That(h.RT.Errors, Is.Empty, string.Join("; ", h.RT.Errors));
    }

    [Test]
    [GameData]
    public void AnIdleAvatarPreviewControllerAllocatesNothingPerTick()
    {
        Packs();
        var model = NewModel();
        var (h, c) = LoadGacha(model, true);
        for (int i = 0; i < 30; i++) h.Player.Tick();
        long per = Alloc.Least(() => { for (int i = 0; i < 200; i++) { c.Process(); } }) / 200;
        Assert.That(per, Is.LessThanOrEqualTo(64), "the dialog's own per-frame work does not build the avatar again");
    }

    [Test]
    [GameData]
    public void PaletteColoringPutsColourZeroOfPalette10001OnEveryPreviewItem()
    {
        // UIMeratMarketDialog::OnCheckPreviewColoring -> Customize::FUN_140cd3480(on, 0x2711): GetPaletteColor(0x2711, 0) on every added item
        Packs();
        var model = NewModel();
        var rows = model.Tables.ColorPalettes.Rows(ShopAvatarPreview.ColoringPalette);
        TestContext.Out.WriteLine($"{DataSets.Name}: palette 0x2711 has {rows.Count} colours");
        Assert.That(rows, Is.Not.Empty, "the data has the preview colouring palette");
        var first = rows[0];
        var p = new ShopAvatarPreview(model.Tables.ItemModels, model.Tables) { Gender = () => 1, Now = () => 100 };   // as MeratMarketDialogController.InitAvatars
        var items = Dressable(model, p);
        Assert.That(items, Is.Not.Empty);
        foreach (var item in items) p.TryOnItem(item);
        var own = new List<EquipItem> { Own(111, 1) };
        var mine = p.Items.Select(i => i.Uid).ToHashSet();

        Assert.That(p.Dress(own, null).Where(e => mine.Contains(e.Uid)).Select(e => e.Color), Is.All.EqualTo(default(EquipColor)), "off: palette defaults");
        p.PaletteColoring = true;
        var worn = p.Dress(own, null);
        var tinted = worn.Where(e => mine.Contains(e.Uid)).ToList();
        Assert.That(tinted, Is.Not.Empty);
        TestContext.Out.WriteLine($"{DataSets.Name}: {items.Count} dressable items tried on, {tinted.Count} preview pieces coloured");
        foreach (var e in tinted)
        {
            Assert.That(e.Color.PaletteId, Is.EqualTo(first.PaletteId), $"item {e.Id}");
            Assert.That(e.Color.Index, Is.EqualTo(first.ColorSN), $"item {e.Id}");
            Assert.That(e.Color.Primary, Is.EqualTo(new Rgba((byte)first.Ch0, (byte)(first.Ch0 >> 8), (byte)(first.Ch0 >> 16), (byte)(first.Ch0 >> 24))), $"item {e.Id}");
            Assert.That(e.Color.Secondary.R, Is.EqualTo((byte)(first.Ch1 >> 16)), $"item {e.Id}");
        }
        Assert.That(worn.Single(e => e.Id == 111).Color, Is.EqualTo(default(EquipColor)), "the player's own items keep their colour");
        p.PaletteColoring = false;
        Assert.That(p.Dress(own, null).Where(e => mine.Contains(e.Uid)).Select(e => e.Color), Is.All.EqualTo(default(EquipColor)), "off again: the palette defaults back");
    }

    [Test]
    [GameData]
    public void PaletteColoringColoursEveryDressableItem()
    {
        // the whole item list: every item ApplyItemToAvatar dresses, tried on alone with the preview colouring on, wears palette
        // 0x2711's first colour (Customize::FUN_140cd3480 colours every added item, no per-item exception)
        var packs = Packs();
        var model = NewModel();
        var first = model.Tables.ColorPalettes.Rows(ShopAvatarPreview.ColoringPalette)[0];
        int items = 0, dressable = 0, tried = 0, coloured = 0;
        var wrong = new List<int>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            items++;
            var d = model.Tables.Items.Get(id);
            int gender = d == null ? -1 : d.IsGenderAllowed(1) ? 1 : d.IsGenderAllowed(0) ? 0 : -1;
            var p = new ShopAvatarPreview(model.Tables.ItemModels, model.Tables) { Gender = () => gender, Now = () => 100, PaletteColoring = true };
            if (gender < 0 || !p.IsDressed(d)) continue;
            dressable++;
            if (!p.TryOnItem(Make(model, id))) continue;
            tried++;
            var pieces = p.Dress(new List<EquipItem>(), null);
            if (pieces.Count > 0 && pieces.All(e => e.Color.PaletteId == first.PaletteId && e.Color.Index == first.ColorSN)) coloured++;
            else wrong.Add(id);
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {items} items, {dressable} dressable, {tried} tried on, {coloured} coloured; not coloured: {string.Join(' ', wrong.Take(20))}");
        Assert.That(tried, Is.GreaterThan(0));
        Assert.That(wrong, Is.Empty, "every tried-on item wears the colouring palette's first colour");
    }
}
