using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pet extraction window (uipetextractionscrolldialog, UIPetExtractionScrollDialog 0x4f4a; needs MS2_DATA): the pet
/// drop (FUN_140e71d40) and its badge, onOk's confirm and the scroll use (OnConfirmUseScroll), the PetSkinBadge answer
/// (vfunc_79) and the inventory's PetExtraction use (@0x140d21a10).</summary>
[DataFixture]
public class PetExtractionScrollDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const long ScrollUid = 9, PetUid = 7, BadgeUid = 11;

    sealed class Rig
    {
        public PetExtractionScrollDialogController C = new();
        public List<(long, string)> Used = new();
        public List<string> Notices = new();
        public List<MessageBoxData> Boxes = new();
        public Dictionary<long, Item> Inv = new();
        public UiModel Model;
        public UiHost Host;
        public PetData Pet;
        public int PetItemId;
        public bool WasClosed;
        public int InventoryRedraws;

        public Rig(bool defaultItemName = false)
        {
            if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
            Model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
            Model.Features.Add(PetExtractionScrollDialogController.FeatureId);
            var pets = Model.Tables.Pets;
            Pet = pets.Ids.Select(pets.Find).FirstOrDefault(p => p.EnablePetExtraction && Model.Tables.Items.Get((int)p.GetItemId()) is { IsPetItem: true } d && d.PetId == p.Id);
            if (Pet == null) Assert.Ignore("no extractable pet item");
            PetItemId = (int)Pet.GetItemId();
            C.UseItem = (u, a) => Used.Add((u, a));
            C.Find = u => Inv.GetValueOrDefault(u);
            C.Notice = Notices.Add;
            C.ShowBox = Boxes.Add;
            C.Text = k => k == "s_petextraction_success" ? "made {0}" : k;
            if (!defaultItemName) C.ItemName = i => "item" + i.ItemId;
            C.Closed += () => WasClosed = true;
            C.InventoryButtons += () => InventoryRedraws++;
            Make(ScrollUid, Model.Tables.GemPetSkinBaseItemID is var g && Model.Tables.Items.Get((int)g) != null ? (int)g : PetItemId);
            C.SetScrollUid(ScrollUid);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item Make(long uid, int id, EquipItem record = null)
        {
            var it = Item.Create(Model.Tables.Items, id, 1);
            it.Uid = uid;
            it.Record = record ?? new EquipItem { Id = id, Uid = uid };
            Inv[uid] = it;
            return it;
        }

        public object Clip(string name) => Host.Get(Host.Entity, name);
    }

    [Test, GameData]
    public void ACloseAtOnceDuringTheCloseTweenStillUnloads()
    {
        // UIDialog::vfunc_68 (uidialog.cpp:620-633): the close at once during the close tween unloads now (vfunc_26, the
        // inventory buttons redrawn). Before: the second Close returned at once and the unload never came.
        var r = new Rig();
        int loaded = r.InventoryRedraws;    // OnLoadComplete's own redraw
        r.C.Close();
        Assert.That((r.C.IsClosed, r.InventoryRedraws - loaded, r.WasClosed), Is.EqualTo((false, 0, true)), "the close tween runs");
        r.C.CloseAtOnce();
        Assert.That((r.C.IsClosed, r.InventoryRedraws - loaded), Is.EqualTo((true, 1)), "the close at once unloads");
        for (int i = 0; i < 120; i++) r.Host.Player.Tick();
        Assert.That(r.InventoryRedraws - loaded, Is.EqualTo(1), "one unload");
    }

    [Test, GameData]
    public void LoadsWithTheTwoSlotsBoundAndOkOff()
    {
        var r = new Rig();
        Assert.That(r.C.ScrollUid, Is.EqualTo(ScrollUid), "SetScrollUid: the scroll is in the inventory");
        Assert.That(r.C.GetBagSlotBindings(r.C.TypeName), Is.EqualTo(new[] { "PetExtractionScrollDialog.0", "PetExtractionScrollDialog.1" }));
        Assert.That(r.C.Pet, Is.Null);
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void SetScrollUidNeedsTheScroll()
    {
        var r = new Rig();
        var c = new PetExtractionScrollDialogController { Find = _ => null };
        c.SetScrollUid(ScrollUid);
        Assert.That(c.ScrollUid, Is.EqualTo(0));
    }

    [Test, GameData]
    public void ADroppedPetShowsTheBadgeItMakes()
    {
        var r = new Rig();
        r.Make(PetUid, r.PetItemId);
        r.C.DropPet(PetUid);
        Assert.That(r.C.TargetUid, Is.EqualTo(PetUid));
        Assert.That(r.C.Pet, Is.SameAs(r.Inv[PetUid]));
        var badge = r.C.Badge;
        Assert.That(badge, Is.Not.Null);
        Assert.That(badge.ItemId, Is.EqualTo((int)r.Model.Tables.GemPetSkinBaseItemID), "gemPetSkinBaseItemID");
        Assert.That(badge.Record.GemType, Is.EqualTo(11), "a pet skin gem");
        Assert.That(badge.Record.GemPetId, Is.EqualTo((int)r.Pet.Id), "holding the pet's id");
        Assert.That(r.C.GetBinding("PetExtractionScrollDialog.1"), Is.Not.Null, "the badge's slot");
        // CItemSocket::InitSlots(GetMaxSocketCount(socketDataId, rarity), 0): the badge's slots, none open (both data sets' badge has
        // no socketDataId, so 0 here)
        var badgeData = r.Model.Tables.Items.Get(badge.ItemId);
        uint slots = r.Model.Tables.ItemSockets.GetMaxSocketCount(badgeData, badge.Rarity, r.Model.IsFeatureEnabled);
        TestContext.Out.WriteLine($"badge {badge.ItemId} rarity {badge.Rarity}: socketDataId {badgeData?.SocketDataId} {slots} socket slots");
        Assert.That(badge.Record.Socket.MaxSlot, Is.EqualTo((int)slots));
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Clip("m_ok"), "enabled")), Is.True, "setData enables ok");
        string name = Rt.ToString(r.Host.Get(r.Host.Get(r.Clip("m_result"), "m_name"), "htmlText"));
        Assert.That(name, Does.Contain("item" + badge.ItemId), "the badge's name in its rank colour");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ANonPetOrAPetWithoutExtractionIsIgnored()
    {
        var r = new Rig();
        r.C.DropPet(ScrollUid);                       // the scroll: not a pet item
        Assert.That((r.C.TargetUid, r.C.Badge), Is.EqualTo((0L, (Item)null)));
        r.Make(PetUid, r.PetItemId);
        r.Pet.EnablePetExtraction = false;
        r.C.DropPet(PetUid);
        Assert.That(r.C.TargetUid, Is.EqualTo(0), "enablePetExtraction off");
        r.Pet.EnablePetExtraction = true;
        r.C.DropPet(1234);                            // not in the inventory
        Assert.That(r.C.TargetUid, Is.EqualTo(0));
    }

    [Test, GameData]
    public void OkAsksAndTheYesUsesTheScrollWithThePetUid()
    {
        var r = new Rig();
        r.C.OnCallback("onOk", Array.Empty<object>());
        Assert.That(r.Boxes, Is.Empty, "no target: nothing");
        r.Make(PetUid, r.PetItemId);
        r.C.DropPet(PetUid);
        r.C.OnCallback("onOk", Array.Empty<object>());
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var box = r.Boxes[0];
        Assert.That((box.Type, box.Msg), Is.EqualTo((1, "s_petextraction_conform")));
        box.Callback(1, box);
        Assert.That(r.Used, Is.Empty, "no: nothing");
        box.Callback(0, box);
        Assert.That(r.Used, Is.EqualTo(new[] { (ScrollUid, "7") }), "ItemUseRequest(scroll, \"{target uid}\")");
        r.Inv.Remove(ScrollUid);
        box.Callback(0, box);
        Assert.That(r.Used, Has.Count.EqualTo(1), "the scroll gone: nothing");
    }

    [Test, GameData]
    public void TheAnswerIsTheNoticeAndTheClose()
    {
        var r = new Rig();
        r.Make(PetUid, r.PetItemId);
        var record = new EquipItem { Id = (int)r.Model.Tables.GemPetSkinBaseItemID, Uid = BadgeUid, GemType = 11 };
        var badge = r.Make(BadgeUid, record.Id, record);
        r.C.OnResult(new PetSkinBadge(PetSkinBadge.Extracted, PetUid, BadgeUid, (int)r.Pet.Id));
        Assert.That(record.GemPetId, Is.EqualTo((int)r.Pet.Id), "CGemPetSkin::vfunc_3");
        Assert.That(r.Notices, Is.EqualTo(new[] { "made item" + badge.ItemId }));
        Assert.That(r.WasClosed, Is.True);
    }

    [Test, GameData]
    public void TheErrorsAreTheirNotices()
    {
        foreach (var (result, key) in new[] { (2, "s_petextraction_inventoryfull"), (3, "s_petextraction_invalid"), (9, "s_petextraction_invalid") })
        {
            var r = new Rig();
            r.C.OnResult(new PetSkinBadge((byte)result, 0, 0, 0));
            Assert.That(r.Notices, Is.EqualTo(new[] { key }), "result " + result);
            Assert.That(r.WasClosed, Is.True);
        }
        // a made badge the inventory has not: no notice, still the close
        var q = new Rig();
        q.C.OnResult(new PetSkinBadge(0, PetUid, BadgeUid, 1));
        Assert.That((q.Notices.Count, q.WasClosed), Is.EqualTo((0, true)));
    }

    [Test, GameData]
    public void WithoutTheGemPetSkinFeatureTheAnswerIsIgnored()
    {
        var r = new Rig();
        r.Model.Features.Remove(PetExtractionScrollDialogController.FeatureId);
        r.Make(PetUid, r.PetItemId);
        var record = new EquipItem { Id = (int)r.Model.Tables.GemPetSkinBaseItemID, Uid = BadgeUid, GemType = 11 };
        r.Make(BadgeUid, record.Id, record);
        r.C.OnResult(new PetSkinBadge(PetSkinBadge.Extracted, PetUid, BadgeUid, (int)r.Pet.Id));
        r.C.OnResult(new PetSkinBadge(PetSkinBadge.InventoryFull, 0, 0, 0));
        Assert.That((record.GemPetId, r.Notices.Count, r.WasClosed, r.C.IsClosed), Is.EqualTo((0, 0, false, false)),
            "vfunc_79 returns before the result without feature 0x6c");
    }

    [Test, GameData]
    public void TheInventoryRedrawsOnTheLoadAndTheUnload()
    {
        var r = new Rig();
        Assert.That(r.InventoryRedraws, Is.EqualTo(1), "OnLoadComplete: RefreshInventoryDialog");
        var closedAtRedraw = new List<bool>();
        r.C.InventoryButtons += () => closedAtRedraw.Add(r.C.IsClosed);
        r.C.Close();
        for (int i = 0; i < 300 && !r.C.IsClosed; i++) r.Host.Player.Tick();
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(closedAtRedraw, Is.EqualTo(new[] { true }), "vfunc_26: RefreshInventoryDialog once, on the unload");
    }

    [Test, GameData]
    public void DroppedPetPreviewUsesClientIconAndFullNames()
    {
        // UIPetExtractionScrollDialog::FUN_140e71d40 (@0x140e71d40, uipetextractionscrolldialog.cpp:377, 381) and
        // vfunc_79 (@0x140e712e0, :256) format names with CItem::FUN_140527b10 (ItemTooltip.Name), and the Result slot
        // resolves CGemPetSkin::vfunc_10 (@0x1405a6c10, itemgem.cpp:895-905) for its icon.
        var r = new Rig(defaultItemName: true);
        var tables = r.Model.Tables;
        var pet = tables.Pets.Find(61000002) is { EnablePetExtraction: true } slime
            && tables.Items.Get((int)slime.GetItemId()) is { IsPetItem: true }
            ? slime : r.Pet;
        int petItemId = (int)pet.GetItemId();
        var petItemData = tables.Items.Get(petItemId);
        Assert.That(petItemData, Is.Not.Null);

        r.Make(PetUid, petItemId);
        r.C.DropPet(PetUid);
        var badge = r.C.Badge;
        Assert.That(badge, Is.Not.Null);

        // Result slot icon resolves from the pet's item, not badge 70100000's Data.IconPath
        var slotObj = r.C.GetBinding("PetExtractionScrollDialog.1");
        Assert.That(slotObj, Is.Not.Null);
        string slotIcon = Rt.ToString(r.Host.Get(slotObj, "iconPath"));
        Assert.That(slotIcon, Is.EqualTo(petItemData.IconPath));
        Assert.That(slotIcon, Is.Not.Empty);
        Assert.That(slotIcon, Is.Not.EqualTo(badge.Data.IconPath));

        // Result slot tooltip resolves both iconPath and full gem name (table 1 + table 0x3b)
        string baseName = tables.ItemName(badge.ItemId);
        string petName0x3b = tables.StringTableText(0x3b, pet.Id);
        Assert.That(baseName, Is.Not.Empty);
        Assert.That(petName0x3b, Is.Not.Empty, $"table 0x3b pet name for {pet.Id}");
        string expectedBadgeName = baseName + petName0x3b;
        var tip = r.C.GetSlotTooltip("PetExtractionScrollDialog.1");
        Assert.That(tip["iconPath"], Is.EqualTo(petItemData.IconPath));
        Assert.That(tip["itemName"], Is.EqualTo(expectedBadgeName));

        // setData populates m_result.m_name with the full badge name (not bare itemname.xml)
        string resultHtml = Rt.ToString(r.Host.Get(r.Host.Get(r.Clip("m_result"), "m_name"), "htmlText"));
        Assert.That(resultHtml, Does.Contain(expectedBadgeName));

        // OnResult formats s_petextraction_success with the full badge name too
        var rec = new EquipItem { Id = badge.ItemId, Uid = BadgeUid, GemType = 11 };
        r.Make(BadgeUid, badge.ItemId, rec);
        r.C.OnResult(new PetSkinBadge(PetSkinBadge.Extracted, PetUid, BadgeUid, (int)pet.Id));
        Assert.That(r.Notices, Is.EqualTo(new[] { "made " + expectedBadgeName }));

        // Whole-list sweep of extractable pets: CGemPetSkin::vfunc_11 (table 0x3b) matches CItem::FUN_140527b10
        int totalExt = 0, withName = 0, missingName = 0;
        var probe = Item.Create(tables.Items, badge.ItemId, badge.Rarity);
        var tipHelper = new ItemTooltip(r.Model, 0);
        foreach (uint pid in tables.Pets.Ids)
        {
            if (tables.Pets.Find(pid) is not { EnablePetExtraction: true }) continue;
            totalExt++;
            string pn = tables.StringTableText(0x3b, pid);
            probe.Record = new EquipItem { Id = badge.ItemId, GemType = 11, GemPetId = (int)pid };
            string expected = pn.Length > 0 ? baseName + pn : baseName;
            Assert.That(tipHelper.Name(probe), Is.EqualTo(expected), $"pet {pid}");
            if (pn.Length > 0) withName++; else missingName++;
        }
        TestContext.Out.WriteLine($"extractable pets: {totalExt}, table 0x3b named: {withName}, blank (matches CStringTable): {missingName}");
        Assert.That(withName, Is.GreaterThan(0));
    }
}
