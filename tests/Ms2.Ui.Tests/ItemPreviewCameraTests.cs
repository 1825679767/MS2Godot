using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Formats.World;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>ItemPreview::SetupCameraForItem (itempreview.cpp:364-447) and ApplyItemToAvatar's emotion branch: the angle each item kind
/// turns the preview avatar to, the PC camera's steps done, and the emotion an emotion item plays (needs MS2_DATA, both data sets).</summary>
[DataFixture]
public class ItemPreviewCameraTests
{
    internal static List<ItemData> AllItems(PackSet packs, GameTables tables)
    {
        var ids = new List<int>();
        var file = new System.Text.RegularExpressions.Regex(@"^itemdata/\d+\.xml$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var e in packs.List("Xml").Where(e => file.IsMatch(e.Replace('\\', '/'))))
            foreach (var x in GameStrings.Parse(packs.Read("Xml", e)).Root.Elements("item"))
                if (int.TryParse((string)x.Attribute("id"), out int id)) ids.Add(id);
        if (ids.Count == 0) ids.AddRange(ItemDataTable.PerItemIndex(packs.List("Xml")).Keys);
        return ids.Distinct().Select(id => tables.Items.Get(id)).Where(d => d != null).ToList();
    }

    // itempreview.cpp:422-428: the cube constants' preset with m_fMinDistance 300. The eye stands farther out than that, so it is
    // the farthest the view zooms to, and a reset returns to it.
    [Test, GameData]
    public void TheFurnishingCameraIsTheCubeConstantsPreset()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var c = ItemPreviewCamera.Cube(t);
        float eye = MathF.Sqrt(420f * 420f + 350f * 350f);
        Assert.That(c.EyeDistance, Is.EqualTo(eye).Within(0.01f), "UgcshopCubeCameraPos (420, 0, 350)");
        Assert.That((c.Target.Z, c.Closest, c.Farthest), Is.EqualTo((80f, 450f, 300f)));

        var zoom = new AvatarZoom(c.EyeDistance, c.Farthest, c.Closest, c.Speed, c.Steps, c.StepsDone);
        zoom.Start(false);
        for (int i = 0; i < 600; i++) zoom.Update(1f / 60f);
        Assert.That(zoom.Distance, Is.EqualTo(eye).Within(0.01f), "no farther out than the eye");
        zoom.Start(true);
        for (int i = 0; i < 600; i++) zoom.Update(1f / 60f);
        Assert.That(zoom.Distance, Is.EqualTo(450f).Within(0.01f), "UgcshopCubeCameraMinDistance");
        zoom.Reset();
        Assert.That(zoom.Distance, Is.EqualTo(eye).Within(0.01f));
    }

    // FUN_141b48480 / GetPreviewFrameWidth: every item of the data gets the angle its kind names, and none gets one it should not
    [Test, GameData]
    public void EveryItemKindTurnsTheAvatarByTheClientsTable()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var items = AllItems(packs, tables);
        var seen = new SortedDictionary<string, int>();
        foreach (var d in items)
        {
            float? angle = ItemPreviewCamera.Angle(d, tables);
            int slot = tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
            string kind;
            if (slot != 0 && d.IsEquip) { Assert.That(angle, Is.EqualTo(slot == 7 ? 90f : slot == 10 ? 334f : 270f), $"equip {d.Id} slot {slot}"); kind = $"equip{(slot is 7 or 10 ? slot.ToString() : "")}"; }
            else if (d.IsInstallItem) { Assert.That(angle, Is.AnyOf(135f, 300f), $"install {d.Id}"); kind = angle == 300f ? "installNpc" : "install"; }
            else if (d.IsPetItem) { Assert.That(angle, Is.EqualTo(300f), $"pet {d.Id}"); kind = "pet"; }
            else if (d.IsGemItem) { Assert.That(angle, Is.EqualTo(d.GemSubtype == 6 ? 316f : 300f), $"gem {d.Id}"); kind = "gem" + (d.GemSubtype == 6 ? "6" : ""); }
            else { Assert.That(angle, Is.Null, $"item {d.Id} type {d.Type}"); kind = "none"; }
            seen[kind] = seen.GetValueOrDefault(kind) + 1;
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {items.Count} items: {string.Join(" ", seen.Select(p => $"{p.Key}={p.Value}"))}");
        Assert.That(seen.GetValueOrDefault("equip"), Is.GreaterThan(0));
    }

    // the PC camera starts 2 steps out for an emotion, skill, type 0x17 or ride item, 1 for a gem of type 5 or 6, 2 for type 8
    [Test, GameData]
    public void StepsDoneFollowTheItemKind()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var n = 0;
        foreach (var d in AllItems(packs, tables))
        {
            int expect = d.IsEmotionItem || d.IsSkillItem || ItemPreviewCamera.IsInstrumentItem(d) || d.IsRideItem ? 2
                : d.GemSubtype is 5 or 6 ? 1 : d.GemSubtype == 8 ? 2 : 0;
            Assert.That(ItemPreviewCamera.StepsDone(d), Is.EqualTo(expect), $"item {d.Id}");
            if (expect != 0) n++;
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {n} items start their camera out");
        Assert.That(n, Is.GreaterThan(0));
    }

    // an emotion item names an emotion skill the preview avatar plays (FUN_1418bce80 -> PCBase::FUN_14166ed70)
    [Test, GameData]
    public void EveryEmotionItemNamesAnEmotionSkill()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var emotions = AllItems(packs, tables).Where(d => d.IsEmotionItem).ToList();
        // items 20200085-20200089 carry SkillId 0 in both data sets: no skill row, so the client's emotion call has nothing to play
        var missing = emotions.Where(d => d.SkillId != 0 && tables.Skills.GetSkillData((uint)d.SkillId) is not { IsEmotion: true }).Select(d => d.Id).ToList();
        TestContext.Out.WriteLine($"{DataSets.Var}: {emotions.Count} emotion items, without an emotion row [{string.Join(",", missing.Take(20))}]");
        Assume.That(emotions, Is.Not.Empty, "no emotion items in this data");
        Assert.That(missing, Is.Empty);
    }

    // the opened preview carries the angle, the steps done and the emotion
    [Test, GameData]
    public void AnOpenedPreviewTurnsItsAvatarAndKeepsTheEmotion()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var items = AllItems(packs, tables);
        bool Slot(ItemData d, int s) => d.IsEquip && (tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0) == s;
        var ctl = new ItemPreviewController { Notice = _ => { }, Now = () => 1000 };
        int checkedKinds = 0;
        foreach (var (pick, angle, steps) in new (Func<ItemData, bool>, float, int)[]
        {
            (d => Slot(d, 7), 90f, 0), (d => Slot(d, 10), 334f, 0), (d => d.IsEquip && !Slot(d, 7) && !Slot(d, 10) && (tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0) != 0, 270f, 0),
        })
        {
            var d = items.FirstOrDefault(x => pick(x) && x.DoNotPreview == 0 && x.IsGenderAllowed(model.Player.Gender) && x.IsJobAllowed(model.Player.JobGroup));
            if (d == null) continue;
            var item = Item.Create(tables.Items, d.Id, 1);
            if (item == null || !ctl.Open(model, item, 1) || ctl.AvatarControl == null) continue;
            Assert.That(ctl.AvatarControl.Angle.Z, Is.EqualTo(angle), $"item {d.Id}");
            Assert.That(ctl.StepsDone, Is.EqualTo(steps));
            checkedKinds++;
        }
        var emo = items.FirstOrDefault(d => d.IsEmotionItem && d.DoNotPreview == 0 && tables.Skills.GetSkillData((uint)d.SkillId) != null);
        if (emo != null && Item.Create(tables.Items, emo.Id, 1) is { } emoItem && ctl.Open(model, emoItem, 1))
        {
            Assert.That(ctl.EmotionSkill, Is.Not.Null, $"emotion item {emo.Id}");
            Assert.That(ctl.StepsDone, Is.EqualTo(2));
            Assert.That(ctl.AvatarControl.Angle.Z, Is.EqualTo(AvatarControl.PlayerStartZ), "no branch of the angle chain: the copy's own facing");
            checkedKinds++;
        }
        Assume.That(checkedKinds, Is.GreaterThan(0), "no previewable item of these kinds");
    }

    // FUN_140ec1950 (uimeratmarketcommon.cpp:1260): a package is 0x79 before every other class, a type-0x16 item 0x7d after them
    [Test]
    public void TheShopIconClassTakesPackagesFirstAndType16Last()
    {
        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(new ItemData { Id = 11000004, Type = 0x19, FunctionName = "SelectItemBox" }), Is.EqualTo(0x79));
        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(new ItemData { Id = 11000005, Type = 0x19, FunctionName = "UGCMapPackage" }), Is.EqualTo(0),
            "a UGC map package is no package");
        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(new ItemData { Id = 11000006, Type = 0x16 }), Is.EqualTo(0x7d));
        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(null), Is.EqualTo(0));
    }

    // FUN_140ec1950 over every item of the data: each item gets the first class of the client's chain that holds for it
    [Test, GameData]
    public void EveryItemGetsTheFirstShopIconClassOfTheChain()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var counts = new SortedDictionary<int, int>();
        foreach (var d in AllItems(packs, tables))
        {
            int want = ItemPackagePreview.IsPackageItem(d) ? 0x79
                : d.IsEmotionItem || d.IsSkillItem || ItemPreviewCamera.IsInstrumentItem(d) ? 0x7b
                : d.IsInstallItem ? 0x7f : d.IsRideItem ? 0x7b : d.IsScoreItem ? 0x7c : d.Type == 0x16 ? 0x7d : 0;
            Assert.That(Ms2.Ui.Shop.ShopController.IconClass(d), Is.EqualTo(want), $"item {d.Id} type {d.Type}");
            counts[want] = counts.GetValueOrDefault(want) + 1;
        }
        TestContext.Out.WriteLine(DataSets.Var + ": icon classes: " + string.Join(", ", counts.Select(kv => $"0x{kv.Key:x}={kv.Value}")));
        Assert.That(counts.GetValueOrDefault(0x79), Is.GreaterThan(0), "packages");
        Assert.That(counts.GetValueOrDefault(0x7d), Is.GreaterThan(0), "type 0x16 items");
    }

    // the GMS2 files write an instrument item as the OpenInstrument function, not type 0x17: every site that tests the type takes both
    [Test]
    public void AGms2ShapedInstrumentItemTakesTheInstrumentBranchOfThePackageDropAndTheShopIcon()
    {
        var gms2 = new ItemData { Id = 11000001, Type = 10, FunctionName = "OpenInstrument" };
        var kms = new ItemData { Id = 11000002, Type = ItemPreviewCamera.InstrumentItemType };
        var plain = new ItemData { Id = 11000003, Type = 10, FunctionName = "OpenBox" };

        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(gms2), Is.EqualTo(0x7b), "the shop icon class of an OpenInstrument item");
        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(kms), Is.EqualTo(0x7b));
        Assert.That(Ms2.Ui.Shop.ShopController.IconClass(plain), Is.EqualTo(0), "another type-10 item is no action item");

        Assert.That(ItemPreviewController.FindPreviewablePackageItem(new List<ItemData> { plain, gms2 }, skipPet: true), Is.SameAs(gms2),
            "a package dropping an OpenInstrument item previews it (FindPreviewablePackageItem)");
        Assert.That(ItemPreviewController.FindPreviewablePackageItem(new List<ItemData> { plain, kms }, skipPet: false), Is.SameAs(kms));
        Assert.That(ItemPreviewController.FindPreviewablePackageItem(new List<ItemData> { plain }, skipPet: false), Is.Null);
    }

    /// <summary>The two instrument items of the CMS2 files (instruments 101 and 102) whose rows its instrument table does not hold.</summary>
    internal static readonly int[] WithoutInstrumentRowInCms2 = { 34000111, 34000112 };

    // an instrument item (type 0x17) resolves to an instrument row the preview avatar plays (FUN_1418bcfc0 -> AvatarPC::PlayInstrument)
    [Test, GameData]
    public void EveryInstrumentItemNamesAnInstrumentRow()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var instruments = AllItems(packs, tables).Where(d => ItemPreviewCamera.IsInstrumentItem(d)).ToList();
        var missing = instruments.Where(d => d.InstrumentId <= 0 || tables.Instruments.FindInstrument(d.InstrumentId) == null).Select(d => d.Id).ToList();
        TestContext.Out.WriteLine($"{DataSets.Var}: {instruments.Count} instrument items, without a row [{string.Join(",", missing.Take(20))}]");
        Assume.That(instruments, Is.Not.Empty, "no instrument items in this data");
        Assert.That(missing, Is.EquivalentTo(DataSets.Name == "cms2" ? WithoutInstrumentRowInCms2 : Array.Empty<int>()));

        var model = new UiModel(tables) { HasLocalPlayer = true };
        var ctl = new ItemPreviewController { Notice = _ => { }, Now = () => 1000 };
        var d0 = instruments.FirstOrDefault(x => x.DoNotPreview == 0 && x.IsGenderAllowed(model.Player.Gender) && x.IsJobAllowed(model.Player.JobGroup));
        if (d0 != null && Item.Create(tables.Items, d0.Id, 1) is { } it && ctl.Open(model, it, 1))
        {
            Assert.That(ctl.InstrumentRow, Is.Not.Null, $"instrument item {d0.Id}");
            Assert.That(ctl.InstrumentItemId, Is.EqualTo(d0.Id));
            Assert.That(ctl.StepsDone, Is.EqualTo(2));
        }
    }
}
