using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The merge revert window (uiitemmergerevertdialog, UI 0x4f3d; needs MS2_DATA): CheckItem's refusals, the notices, the
/// pick, onOk's send, the answer and the inventory's use mode 17.</summary>
[DataFixture]
public class ItemMergeRevertDialogTests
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

    static string Hex(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    sealed class Rig
    {
        public ItemMergeRevertDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new(), Done = new();
        public Dictionary<long, Item> Inv = new();
        public UiModel Model;
        public UiHost Host;
        public int[] Ids;

        public Rig(bool defaultItemName = false)
        {
            Packs();
            Model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
            Ids = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.Where(i => !string.IsNullOrEmpty(Model.Tables.ItemName(i))).ToArray();
            if (Ids.Length < 3) Assert.Ignore("no three known items");
            C.Send = Sent.Add;
            C.Find = u => Inv.GetValueOrDefault(u);
            C.Notice = Notices.Add;
            C.DoneNotice = Done.Add;
            C.Text = k => k == "s_item_merge_option_revert" && defaultItemName ? "reverted {0}" : k;
            if (!defaultItemName) C.ItemName = i => "item" + i.ItemId;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        Item Make(long uid, int id, int rarity, bool merged)
        {
            var it = Item.Create(Model.Tables.Items, id, rarity);
            it.Uid = uid; it.Rarity = rarity;
            var e = new EquipItem { Id = id, Uid = uid };
            if (merged) e.Options.Stat[4][4] = 10;
            it.Record = e;
            Inv[uid] = it;
            return it;
        }

        /// <summary>A scroll of rank 3 whose kind is the first item's, and the item.</summary>
        public (Item scroll, Item item) Pair(int itemRarity = 3, bool merged = true, int scrollKind = -1, bool fusionable = true)
        {
            Model.Tables.Items.Get(Ids[0]).Fusionable = fusionable ? 1 : 0;
            var item = Make(7, Ids[0], itemRarity, merged);
            var scroll = Make(9, Ids[2], 3, false);
            scroll.Data.FunctionArgs.Clear();
            scroll.Data.FunctionArgs.Add((scrollKind < 0 ? item.Data.MergeRevertKind(Model.Tables.ItemModels.Get) : scrollKind).ToString());
            C.SetItemUid(scroll);
            return (scroll, item);
        }
    }

    [GameData]
    [Test]
    public void LoadsEmpty()
    {
        var r = new Rig();
        Assert.That(r.C.Picked, Is.Null);
        Assert.That(r.Host.Entity, Is.Not.Null);
    }

    [GameData]
    [Test]
    public void CheckItemRefusals()
    {
        var r = new Rig();
        var (scroll, item) = r.Pair();
        Assert.That(r.C.CheckItem(item), Is.EqualTo(ItemMergeRevertDialogController.CheckOk));
        Assert.That(r.C.CheckItem(null), Is.EqualTo(ItemMergeRevertDialogController.CheckInvalidItem));
        r.Pair(fusionable: false);
        Assert.That(r.C.CheckItem(r.Inv[7]), Is.EqualTo(ItemMergeRevertDialogController.CheckInvalidItem));
        (scroll, item) = r.Pair(merged: false);
        Assert.That(r.C.CheckItem(item), Is.EqualTo(ItemMergeRevertDialogController.CheckNoOption));
        (scroll, item) = r.Pair(scrollKind: 9);
        Assert.That(r.C.CheckItem(item), Is.EqualTo(ItemMergeRevertDialogController.CheckSlot));
        (scroll, item) = r.Pair();
        scroll.Rarity = 4;
        Assert.That(r.C.CheckItem(item), Is.EqualTo(ItemMergeRevertDialogController.CheckRank));
        scroll.Rarity = 3;
        r.Inv.Remove(9);
        Assert.That(r.C.CheckItem(item), Is.EqualTo(ItemMergeRevertDialogController.CheckNoScroll));
    }

    [GameData]
    [Test]
    public void NoticesFollowTheCode()
    {
        var r = new Rig();
        r.Pair(scrollKind: 9);
        r.C.UseFromInventory(r.Inv[7]);
        Assert.That(r.Notices.Single(), Is.EqualTo("s_item_merge_option_error_invalid_revert_slot"));
        Assert.That(r.C.Picked, Is.Null);
        r.Notices.Clear();
        r.C.ShowErrorMessage(6);
        r.C.ShowErrorMessage(7);
        r.C.ShowErrorMessage(5);
        r.C.ShowErrorMessage(99);
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_item_merge_option_error_invalid_revert_rank", "s_item_merge_option_error_invalid_revert_option", "s_item_merge_option_error_invalid_merge_scroll" }));
    }

    [GameData]
    [Test]
    public void PickThenOkSendsModeSix()
    {
        var r = new Rig();
        var (scroll, item) = r.Pair();
        r.C.UseFromInventory(item);
        Assert.That(r.C.Picked, Is.SameAs(item));
        Assert.That(r.C.OnCallback("OnOk", new object[] { "7" }), Is.True);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemMergeRequest.Revert(9, 7))));
    }

    [GameData]
    [Test]
    public void OkWithUnknownOrRefusedItemSendsNothing()
    {
        var r = new Rig();
        r.Pair();
        r.C.OnCallback("onOk", new object[] { "55" });
        r.C.OnCallback("onOk", Array.Empty<object>());
        r.Pair(merged: false);
        r.C.OnCallback("onOk", new object[] { "7" });
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.OnCallback("other", null), Is.False);
    }

    [GameData]
    [Test]
    public void AnswerNoticesAndCloses()
    {
        var r = new Rig();
        var (_, item) = r.Pair();
        int closed = 0; r.C.Closed += () => closed++;
        r.C.ShowReverted(item);
        Assert.That(r.Done.Single(), Does.Contain("s_item_merge_option_revert").Or.Contain("item"));
        Assert.That(closed, Is.EqualTo(1));
        Assert.That(r.C.ScrollUid, Is.EqualTo(0));
    }

    [GameData]
    [Test]
    public void ClosingForgetsTheScroll()
    {
        var r = new Rig();
        r.Pair();
        r.C.Close();
        Assert.That(r.C.ScrollUid, Is.EqualTo(0));
        Assert.That(r.C.Picked, Is.Null);
    }

    [GameData]
    [Test]
    public void RemoveEmptiesTheSlot()
    {
        var r = new Rig();
        var (_, item) = r.Pair();
        r.C.UseFromInventory(item);
        r.C.RemoveFromSlot();
        Assert.That(r.C.Picked, Is.Null);
    }

    /// <summary>NotifyDragSlot::SlotDragEnd (notifydragslot.cpp:113-118): a drag off the slot that ends on no slot keeps the item
    /// over the UI (vfunc_12) and takes it out over the world (ItemScrollSlot::vfunc_17, itemscrollslot.cpp:104-110).</summary>
    [GameData]
    [Test]
    public void ADragOffTheSlotTakesTheItemOutOnlyOverTheWorld()
    {
        var r = new Rig();
        var (_, item) = r.Pair();
        var reg = new BindingRegistry();
        reg.Add(r.C);
        r.C.UseFromInventory(item);
        bool overUi = true;
        r.C.CursorOverUi = () => overUi;
        NotifyDragSlot.SlotDragEnd(reg, new object[] { r.C.TypeName, null });
        Assert.That(r.C.Picked, Is.SameAs(item), "over the UI the item stays");
        overUi = false;
        NotifyDragSlot.SlotDragEnd(reg, new object[] { r.C.TypeName, "nowhere" });
        Assert.That(r.C.Picked, Is.Null, "over the world the item is taken out");
    }

    [GameData]
    [Test]
    public void ATierOptionShowsItsTierText()
    {
        // GetMergeOptionDescription(item, 1) (uiitemmergerevertdialog.cpp:198 -> itemmergeoptiontable.cpp:608): a tier
        // ability's row is the tooltip's tier text (FUN_140631830 -> FUN_140630ea0), not "name value"
        var r = new Rig();
        r.Model.Player.JobGroup = 10;
        foreach (int f in new[] { 0xe7, 8, 0x12, 0x25 }) r.Model.Features.Add(f);   // every job group offered (FUN_1402226b0)
        var (_, item) = r.Pair();
        ((EquipItem)item.Record).Options.Special[4][0x4e] = 2;
        r.C.UseFromInventory(item);
        Assert.That(r.C.Picked, Is.SameAs(item));
        var tip = new ItemTooltip(r.Model, 0);
        string tier = tip.SkillTierText(0x4e, 2, item.Data);
        Assert.That(tier, Is.Not.Empty, "the tier text of tier 2 for the item's jobs");
        string want = Ms2.Formats.World.ReservedWords.StripTags(
            Ms2.Quest.ClientFormat.Format("{0}{1}", "s_tooltip_itemoption_kinds_merge", tip.MergeOptionDescription(item)));
        Assert.That(r.C.OptionText, Is.EqualTo(want));
        Assert.That(r.C.OptionText, Does.Contain(Ms2.Formats.World.ReservedWords.StripTags(tier)));
        Assert.That(r.C.OptionText, Does.Not.Contain(r.Model.Tables.SpecialAbilityName(0x4e) + " 2"), "not the name and value");
    }

    [Test]
    public void MergeKindOfSubtypes()
    {
        var d = new ItemData();
        Assert.That(d.MergeRevertKind(null), Is.EqualTo(1));
    }

    /// <summary>FUN_14053e410 (itemdata.cpp:1348) with FUN_14053d460's type 0x17 branch (:893-921): a model holding group types 5 and 4 is kind 2.</summary>
    [Test]
    public void MergeKindOfATypeSeventeenItemFollowsItsModelsHands()
    {
        static ItemModelTable.Model M(params int[] types) => new(false, 0, new int[0], types);
        var models = new Dictionary<int, ItemModelTable.Model> { [2] = M(5, 4), [3] = M(5), [4] = M(4) };
        Func<int, ItemModelTable.Model> of = p => models.GetValueOrDefault(p);
        Assert.That(new ItemData { Type = 0x17, ItemPreset = 2 }.MergeRevertKind(of), Is.EqualTo(2), "both hands");
        Assert.That(new ItemData { Type = 0x17, ItemPreset = 3 }.MergeRevertKind(of), Is.EqualTo(1));
        Assert.That(new ItemData { Type = 0x17, ItemPreset = 4 }.MergeRevertKind(of), Is.EqualTo(1));
        Assert.That(new ItemData { Type = 0x17, ItemPreset = 9 }.MergeRevertKind(of), Is.EqualTo(1), "no model");
        Assert.That(new ItemData { Type = 1, Subtype = 0x16 }.MergeRevertKind(of), Is.EqualTo(2));
        Assert.That(new ItemData { Type = 1, Subtype = 0x33 }.MergeRevertKind(of), Is.EqualTo(2));
        Assert.That(new ItemData { Type = 1, Subtype = 0x1e }.MergeRevertKind(of), Is.EqualTo(1));
    }

    [Test]
    public void RevertMesoMatchesPrecompiledLua()
    {
        // Verified against calcItemMergeRevertMeso in both KMS and GMS2 Precompiled.m2d (CLua::CalcItemMergeRevertMeso @0x140679790).
        var c = new ItemMergeRevertDialogController();
        foreach (int sub in new[] { 0, 1, 13, 21, 23, 31 })
        {
            Assert.That(c.RevertMeso(1, sub), Is.EqualTo(0L));
            Assert.That(c.RevertMeso(2, sub), Is.EqualTo(0L));
            Assert.That(c.RevertMeso(3, sub), Is.EqualTo(100_000L));
            Assert.That(c.RevertMeso(4, sub), Is.EqualTo(250_000L));
            Assert.That(c.RevertMeso(5, sub), Is.EqualTo(500_000L));
            Assert.That(c.RevertMeso(6, sub), Is.EqualTo(500_000L));
        }
        Assert.That(c.RevertMeso(1, 22), Is.EqualTo(0L));
        Assert.That(c.RevertMeso(2, 22), Is.EqualTo(0L));
        Assert.That(c.RevertMeso(3, 22), Is.EqualTo(200_000L));
        Assert.That(c.RevertMeso(4, 22), Is.EqualTo(500_000L));
        Assert.That(c.RevertMeso(5, 22), Is.EqualTo(1_000_000L));
        Assert.That(c.RevertMeso(6, 22), Is.EqualTo(1_000_000L));
    }

    [GameData]
    [Test]
    public void PickedItemPassesRevertMesoPriceToMovie()
    {
        var r = new Rig();
        var (_, item) = r.Pair(itemRarity: 3);
        r.C.UseFromInventory(item);
        long expected = ItemMergeRevertDialogController.CalcRevertMeso(item.Rarity, item.Data.EquipSubtype);
        Assert.That(expected, Is.GreaterThan(0L));
        Assert.That(r.C.LastPrice, Is.EqualTo(expected));
        r.C.RemoveFromSlot();
        Assert.That(r.C.LastPrice, Is.EqualTo(0L));
    }

    /// <summary>The window's name line is CItem::FUN_140528160, the name in its rarity's colour (uiitemmergerevertdialog.cpp:205); the
    /// notice after it is the plain name (:216).</summary>
    [GameData]
    [Test]
    public void TheShownNameHasItsRaritysColourAndTheNoticeHasNot()
    {
        var r = new Rig();
        var (_, item) = r.Pair();
        object name = null;
        r.Host.Invoked += (_, method, args) => { if (method == "setData") name = r.Host.Get(args[0], "name"); };
        r.C.UseFromInventory(item);
        string plain = "item" + item.ItemId;
        Assert.That(name, Is.EqualTo($"<FONT color='#{r.Model.Tables.Items.TextColor(item.Rarity):x}'>{plain}</FONT>"));
        r.C.Text = _ => "{0}";
        r.C.ShowReverted(item);
        Assert.That(r.Done.Single(), Is.EqualTo(plain));
    }

    [GameData]
    [Test]
    public void DefaultItemNameUsesClientFormatForEnchantedItem()
    {
        // UIItemMergeRevertDialog::FUN_140e4c630 / FUN_140e4cda0 (uiitemmergerevertdialog.cpp:205, 216) format the item name
        // via CItem::FUN_140527b10 (ItemTooltip.FormatName), keeping the +N enchant prefix.
        var r = new Rig(defaultItemName: true);
        var (_, item) = r.Pair(itemRarity: 3);
        item.EnchantLevel = 15;
        string expected = "+15 " + r.Model.Tables.ItemName(item.ItemId);
        r.C.UseFromInventory(item);
        string shown = "";
        void Walk(Ms2.Avm2.Flash.AsDisplayObject d)
        {
            if (d is Ms2.Avm2.Flash.AsTextField tf && tf.Text?.Contains(expected) == true)
                shown = tf.Text;
            if (d is Ms2.Avm2.Flash.AsContainer c)
                foreach (var ch in c.Children) Walk(ch);
        }
        Walk(r.Host.Player.Root);
        Assert.That(shown, Does.Contain(expected));
        r.C.ShowReverted(item);
        Assert.That(r.Done.Single(), Is.EqualTo("reverted " + expected));
    }
}
