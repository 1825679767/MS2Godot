using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The extraction scroll window (uiitemextractionscrolldialog as UIItemExtractionScrollDialog, UI 0x4f49): the table's
/// ScrollCount and ResultItemID (CItemExtractionTable), the drop and its made item (FUN_140e4a920), onOk's confirm and send
/// (OnOk @0x140e4b380, SendItemExtractionScroll @0x140e4a4b0) and the GlamourAnvil answers (vfunc_79 @0x140e4a010).</summary>
[DataFixture]
public class ItemExtractionScrollDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static string Hex(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    const long ScrollUid = 900, ItemUid = 41, MadeUid = 42;

    sealed class Rig
    {
        public ItemExtractionScrollDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new();
        public List<bool> Logged = new();
        public List<MessageBoxData> Boxes = new();
        public List<Item> Stored = new();
        public Dictionary<long, Item> Inv = new();
        public int Refreshes;
        public UiModel Model;
        public UiHost Host;
        public Player Player;
        public int ItemId, ResultId;
        public uint Count;

        public Rig()
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Model.Features.Add(ItemExtractionScrollDialogController.FeatureId);
            var t = Model.Tables.Extraction;
            ItemId = t.ItemIds.FirstOrDefault(id => Item.Create(Model.Tables.Items, id, 1)?.Data != null
                && Item.Create(Model.Tables.Items, t.ResultItemId(id), 1)?.Data != null);
            Assert.That(ItemId, Is.Not.Zero, "no extraction row whose items are in the data");
            ResultId = t.ResultItemId(ItemId);
            Count = t.ScrollCount(ItemId)!.Value;
            var scroll = Item.Create(new ItemData { Id = 20300002, Type = 3, FunctionName = "ItemExtraction" }, 1);
            scroll.Uid = ScrollUid;
            Inv[ScrollUid] = scroll;
            C.Send = Sent.Add;
            C.FindItem = u => Inv.GetValueOrDefault(u);
            C.Store = it => { Stored.Add(it); Inv[it.Uid] = it; };
            C.ShowData = Boxes.Add;
            C.NoticeText += (text, log) => { Notices.Add(text); Logged.Add(log); };
            C.InventoryRefresh += () => Refreshes++;
            C.SetScrollUid(ScrollUid);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Player = p;
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) Player.Tick();
        }

        public void TickClosed() { for (int i = 0; i < 120 && !C.IsClosed; i++) Player.Tick(); }

        public string T(string key) => Model.Tables.Common(key);
        public string F(string key, params object[] a) => ClientFormat.Format(T(key), a);

        public Item Add(long uid, int id, int tries)
        {
            var it = Item.Create(Model.Tables.Items, id, 1);
            it.Uid = uid;
            it.Record = new EquipItem { Id = id, Uid = uid, GlamorForges = (ushort)tries,
                Color = new EquipColor(new Rgba(1, 2, 3, 4), default, default, 2, 9), Transfer = new ItemTransfer { SocketTransferEnabled = true } };
            Inv[uid] = it;
            return it;
        }
    }

    [GameData]
    [Test]
    public void ACloseAtOnceDuringTheCloseTweenStillUnloads()
    {
        // UIDialog::vfunc_68 (uidialog.cpp:620-633): a forced close (a field change) while the close tween runs still runs
        // vfunc_67 with the tween off, so the unload (vfunc_26, the inventory refreshed) comes now. Before: the second Close
        // returned at once, the unload never came and the inventory kept break and lock off.
        var r = new Rig();
        int loaded = r.Refreshes;    // OnLoadComplete's own refresh
        r.C.Close();
        Assert.That((r.C.IsClosed, r.Refreshes - loaded), Is.EqualTo((false, 0)), "the close tween runs");
        r.C.CloseAtOnce();
        Assert.That((r.C.IsClosed, r.Refreshes - loaded), Is.EqualTo((true, 1)), "the close at once unloads");
        r.TickClosed();
        Assert.That(r.Refreshes - loaded, Is.EqualTo(1), "one unload");
    }

    [GameData]
    [Test]
    public void TheTableGivesEveryRowItsScrollsAndResult()
    {
        Packs();
        var t = GameTables.Shared(packs, "en").Extraction;
        Assert.That(t.ItemIds, Is.Not.Empty);
        foreach (int id in t.ItemIds)
        {
            Assert.That(t.ScrollCount(id), Is.Not.Null.And.GreaterThan(0u), $"{id}");
            Assert.That(t.ResultItemId(id), Is.GreaterThan(0), $"{id}");
        }
        Assert.That((t.ScrollCount(1), t.ResultItemId(1)), Is.EqualTo(((uint?)null, 0)), "no row: none");
    }

    [GameData]
    [Test]
    public void LoadsWithTheScrollAndSendsNothing()
    {
        var r = new Rig();
        Assert.That((r.C.ScrollUid, r.C.TargetUid, r.C.Target, r.C.IsClosed, r.Sent.Count, r.Refreshes),
            Is.EqualTo((ScrollUid, 0L, (Item)null, false, 0, 1)), "OnLoadComplete refreshes the inventory once");
        var other = new ItemExtractionScrollDialogController { FindItem = _ => null };
        other.SetScrollUid(5);
        Assert.That(other.ScrollUid, Is.Zero, "a scroll not held is not taken");
    }

    [GameData]
    [Test]
    public void TheDropMakesTheResultWithTheLookAndNoSocketTransfer()
    {
        var r = new Rig();
        var item = r.Add(ItemUid, r.ItemId, 2);
        r.C.Drop(ItemUid);
        Assert.That((r.C.TargetUid, r.C.Target, r.C.Made?.ItemId, r.Sent.Count, r.Notices.Count),
            Is.EqualTo((ItemUid, item, (int?)r.ResultId, 0, 0)));
        var made = r.C.Made.Record;
        Assert.That((made.Color, made.Transfer.SocketTransferEnabled, made.Transfer.BreakDisabled), Is.EqualTo((item.Record.Color, false, true)));
        Assert.That(r.C.GetBagSlotBindings(ItemExtractionScrollDialogController.Bag),
            Is.EqualTo(new[] { "ItemExtractionScrollDialog.0", "ItemExtractionScrollDialog.1" }));
        Assert.That(r.C.IsDragSlot("ItemExtractionScrollDialog.1"), Is.True);
    }

    [GameData]
    [Test]
    public void NoTriesOrNoRowIsRefused()
    {
        var r = new Rig();
        r.Add(ItemUid, r.ItemId, 0);
        r.C.Drop(ItemUid);
        var ext = r.Model.Tables.Extraction;
        int norow = ext.ItemIds.Select(ext.ResultItemId).First(id => !ext.HasRow(id) && Item.Create(r.Model.Tables.Items, id, 1)?.Data != null);
        r.Add(43, norow, 3);
        r.C.Drop(43);
        r.C.Drop(99);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.T("s_itemextraction_cannot"), r.T("s_itemextraction_cannot") }), "an item not held: nothing");
        Assert.That(r.Logged, Is.EqualTo(new[] { true, true }), "both are chat lines too (:338, :344)");
        Assert.That((r.C.TargetUid, r.C.Made, r.Sent.Count), Is.EqualTo((0L, (Item)null, 0)));
    }

    [GameData]
    [Test]
    public void OkConfirmsWithTheScrollCountAndYesSends()
    {
        var r = new Rig();
        r.C.OnCallback("onOk", Array.Empty<object>());
        Assert.That(r.Boxes, Is.Empty, "no target: nothing");
        r.Add(ItemUid, r.ItemId, 2);
        r.C.Drop(ItemUid);
        r.C.OnCallback("onOk", Array.Empty<object>());
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.Msg), Is.EqualTo((ItemExtractionScrollDialogController.ConfirmBoxType, r.F("s_itemextraction_conform", r.Count))));
        box.Callback(1, box);
        Assert.That(r.Sent, Is.Empty, "no sends nothing");
        box.Callback(0, box);
        Assert.That(Hex(r.Sent.Single()), Is.EqualTo(Hex(new ItemExtractionScrollRequest(ScrollUid, ItemUid))));
    }

    [GameData]
    [Test]
    public void TheExtractedAnswerStoresBothItemsAndCloses()
    {
        var r = new Rig();
        r.Add(ItemUid, r.ItemId, 2);
        var made = r.Add(MadeUid, r.ResultId, 0);
        r.C.Drop(ItemUid);
        var color = new EquipColor(new Rgba(9, 9, 9, 9), default, default, 5, 6);
        var transfer = new ItemTransfer { Max = 1, BreakDisabled = true };
        r.C.OnPacket(new ItemExtractionPacket(ItemExtractionPacket.Ok) { ItemUid = ItemUid, ResultUid = MadeUid, Count = 1, Color = color, Transfer = transfer });
        r.TickClosed();
        Assert.That(r.Stored.Select(s => s.Uid), Is.EqualTo(new[] { MadeUid, ItemUid }));
        Assert.That((r.Inv[MadeUid].Record.Color, r.Inv[MadeUid].Record.Transfer, r.Inv[ItemUid].Record.GlamorForges), Is.EqualTo((color, transfer, (ushort)1)));
        Assert.That(made.Record.Color, Is.Not.EqualTo(color), "the held record is replaced, not edited");
        Assert.That(r.Notices.Single(), Is.EqualTo(r.F("s_itemextraction_success", new ItemTooltip(r.Model, 0).Name(r.Inv[MadeUid]))));
        Assert.That(r.Logged, Is.EqualTo(new[] { false }), "the success line is not put into the chat log (uiitemextractionscrolldialog.cpp:263)");
        Assert.That(r.C.IsClosed, Is.True);
    }

    [GameData]
    [TestCase(ItemExtractionPacket.InventoryFull, "s_itemextraction_inventoryfull")]
    [TestCase(ItemExtractionPacket.LackScroll, "s_itemextraction_lack_scroll")]
    public void TheErrorsShowTheirNoticeAndClose(byte result, string key)
    {
        var r = new Rig();
        r.C.OnPacket(new ItemExtractionPacket(result));
        r.TickClosed();
        Assert.That((r.Notices.Single(), r.C.IsClosed, r.Stored.Count), Is.EqualTo((r.T(key), true, 0)));
        Assert.That(r.Logged, Is.EqualTo(new[] { true }), "a refusal is also a chat line (:267, :271)");
    }

    [GameData]
    [Test]
    public void AnAnswerForAGoneItemKeepsTheWindowAndFeatureOffIgnoresAll()
    {
        var r = new Rig();
        r.C.OnPacket(new ItemExtractionPacket(ItemExtractionPacket.Ok) { ItemUid = 7, ResultUid = 8 });
        r.TickClosed();
        Assert.That((r.C.IsClosed, r.Notices.Count, r.Stored.Count), Is.EqualTo((false, 0, 0)));
        r.Model.Features.Remove(ItemExtractionScrollDialogController.FeatureId);
        r.C.OnPacket(new ItemExtractionPacket(ItemExtractionPacket.InventoryFull));
        r.TickClosed();
        Assert.That((r.C.IsClosed, r.Notices.Count), Is.EqualTo((false, 0)));
    }
}
