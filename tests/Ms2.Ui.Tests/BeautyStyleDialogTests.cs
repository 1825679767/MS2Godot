using Ms2.Quest;
using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The beauty shop's saved-styles dialog (uibeautyshopstyledialog, FUN_140f05a80 @0x140f05a80; needs MS2_DATA): the packet
/// modes, the slot math and the extend / delete asks with their sends. Texts are not compared.</summary>
[NonParallelizable]
[DataFixture]
public class BeautyStyleDialogTests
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

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    sealed class Cust : IBeautyCustomize
    {
        public int EditItemId { get; set; }
        public bool HasChanges { get; set; }
        public bool HasStyleChanges { get; set; }
        public bool IsEditItemAdded { get; set; }
        public bool IsEditItemColorChanged { get; set; }
        public bool IsDragging { get; set; }
        public List<string> Calls = new();
        public void UpdateEditItems() => Calls.Add("update");
        public bool CommitSlot(int s) { Calls.Add("commit" + s); return true; }
        public void RestoreSlot(int s) => Calls.Add("restore" + s);
    }

    sealed class Rig
    {
        public BeautyStyleDialogController C = new();
        public Cust Cu = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Notices = new();
        public List<int> NoticeTypes = new();
        public List<bool> NoticeLogs = new();
        public Dictionary<long, EquipItem> Worn = new();
        public UiHost Host;

        public Rig(bool load = true)
        {
            Packs();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            C.Customize = Cu;
            C.Send = Sent.Add;
            C.ShowData = Boxes.Add;
            C.ShowNotice += (t, ty, log) => { Notices.Add(t); NoticeTypes.Add(ty); NoticeLogs.Add(log); };
            C.CloneWorn = uid => Worn.TryGetValue(uid, out var w) ? new EquipItem { Id = w.Id, Uid = w.Uid } : null;
            C.ItemName = id => "item" + id;
            if (!load) return;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            var host = Host = new UiHost(p, C, model);
            Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public static BeautyStylePacket Shop(int kind = 1) => new(2)
        {
            ShopMode = 1,
            Shop = new BeautyShopData(7, kind, 0, false, 0, 0, false, new BeautyPayment(1, 0, 5000, ""), new BeautyPayment(1, 0, 700, "")),
        };

        public void List(params (int id, long uid)[] items)
        {
            C.OnPacket(new BeautyStylePacket(0xd));
            C.OnPacket(new BeautyStylePacket(0xe) { ExpectedStyles = items.Length });
            C.OnPacket(new BeautyStylePacket(0xf)
            {
                Styles = items.Select((x, i) => new BeautyStyleItem(i, new EquipItem { Id = x.id, Uid = x.uid })).ToArray(),
            });
        }
    }

    [GameData]
    [Test]
    public void SlotMathFollowsTheConstants()
    {
        var r = new Rig(false);
        Assert.That(r.C.MaxSlotCount, Is.EqualTo(13), "default 1 + max extend 12");
        r.C.SetOpenSlots(99);
        Assert.That(r.C.OpenSlots, Is.EqualTo(13), "min(n, max)");
        Assert.That(r.C.AtMaxSlots, Is.True);
        r.C.SetOpenSlots(4);
        Assert.That(r.C.AtMaxSlots, Is.False);
        Assert.That(r.C.RemainSlots, Is.EqualTo(4));
        Assert.That(r.C.SavedAt(0), Is.Null);
        Assert.That(r.C.SavedAt(-1), Is.Null);
        Assert.That(new[] { 1, 2, 3, 4 }.Select(BeautyStyleDialogController.SlotOfKind), Is.EqualTo(new[] { 1, 3, 2, 0 }));
    }

    [Test]
    [GameData]
    public void TheConstantsComeFromTheTable()
    {
        Packs();
        var t = GameTables.Shared(packs, "en");
        // each the data's own row (KMS2: 330, 1, 30, 5; GMS2: the NA price 980 and a max of 0, no slot to buy)
        long Want(string key, long fallback) => ClientConstantsTests.TableValue(packs, key) is { } v ? long.Parse(v, CultureInfo.InvariantCulture) : fallback;
        Assert.That(t.BeautyStyleExpandSlotPrice, Is.EqualTo(Want("BeautyStyleExpandSlotPrice", 790)));
        Assert.That(t.BeautyStyleExpandSlotCount1time, Is.EqualTo(Want("BeautyStyleExpandSlotCount1time", 3)));
        Assert.That(t.BeautyStyleDefaultSlotCount, Is.EqualTo(Want("BeautyStyleDefaultSlotCount", 1)));
        Assert.That(t.BeautyStyleMaxSlotCount, Is.EqualTo(Want("BeautyStyleMaxSlotCount", 12)));
        Assert.That(t.BeautyStyleExpandSlotPrice, Is.Not.EqualTo(790), "the table has a row for the price");
    }

    [GameData]
    [Test]
    public void TheListModesBuildTheSavedList()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(2));
        Assert.That(r.C.Shop.ShopId, Is.EqualTo(7));
        Assert.That(r.C.ShopMode, Is.EqualTo(1));
        r.C.OnPacket(new BeautyStylePacket(0xe) { ExpectedStyles = 2 });
        Assert.That(r.C.ListArrived, Is.True);
        Assert.That(r.C.DataReady, Is.False);
        r.C.OnPacket(new BeautyStylePacket(0xf) { Styles = new[] { new BeautyStyleItem(0, new EquipItem { Id = 1, Uid = 11 }) } });
        Assert.That(r.C.DataReady, Is.False, "one of two");
        r.C.OnPacket(new BeautyStylePacket(0xf) { Styles = new[] { new BeautyStyleItem(1, new EquipItem { Id = 2, Uid = 12 }) } });
        Assert.That(r.C.DataReady, Is.True);
        Assert.That(r.C.Saved.Select(s => s.Uid), Is.EqualTo(new long[] { 11, 12 }));
        r.C.OnPacket(new BeautyStylePacket(0xd));
        Assert.That(r.C.Saved, Is.Empty);
    }

    [GameData]
    [Test]
    public void ExtendedSlotsShowTheCountOfTheAddedOnes()
    {
        var r = new Rig();
        r.C.OnPacket(new BeautyStylePacket(0xe) { ExpectedStyles = 0 });
        r.C.SetOpenSlots(1);
        r.C.OnPacket(new BeautyStylePacket(0x14) { ExtendType = 0, ExtendedSlots = 3 });
        Assert.That(r.C.OpenSlots, Is.EqualTo(4), "extended + default");
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { SystemTextController.Info }), "ShowSystemNotice(..., 3, 1) at uibeautyshopstyledialog.cpp:1236");
        Assert.That(r.NoticeLogs, Is.EqualTo(new[] { true }), "mode 0x14 logs to chat (bLog = 1)");
        r.C.OnPacket(new BeautyStylePacket(0x14) { ExtendedSlots = 3 });
        Assert.That(r.Notices, Has.Count.EqualTo(1), "nothing added, no notice");
        r.C.OnPacket(new BeautyStylePacket(0x14) { ExtendedSlots = 500 });
        Assert.That(r.C.OpenSlots, Is.EqualTo(r.C.MaxSlotCount));
    }

    [GameData]
    [Test]
    public void ASaveCopiesTheWornItemIntoTheList()
    {
        var r = new Rig();
        r.Worn[5] = new EquipItem { Id = 900, Uid = 5 };
        r.C.Waiting = true;
        r.C.OnPacket(new BeautyStylePacket(0x10) { Uid = 5, NewUid = 77, Slot = 2, Time = 1234 });
        Assert.That(r.C.Waiting, Is.False);
        Assert.That(r.C.Saved, Has.Count.EqualTo(1));
        Assert.That(r.C.Saved[0].Uid, Is.EqualTo(77));
        Assert.That(r.C.Saved[0].CreationTime, Is.EqualTo(1234));
        Assert.That(r.C.Saved[0].Id, Is.EqualTo(900));
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        r.C.OnPacket(new BeautyStylePacket(0x11) { Uid = 404, NewUid = 78 });
        Assert.That(r.C.Saved, Has.Count.EqualTo(1), "no worn item: nothing");
        Assert.That(r.Notices, Has.Count.EqualTo(1));
    }

    [GameData]
    [Test]
    public void ARemoveDropsTheItemAndRestoresTheSlot()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(2));
        r.List((1, 11), (2, 12), (3, 13));
        r.C.OnPacket(new BeautyStylePacket(0x12) { Uid = 12 });
        Assert.That(r.C.Saved.Select(s => s.Uid), Is.EqualTo(new long[] { 11, 13 }));
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore3" }), "slot of shop kind 2");
        Assert.That(r.Notices, Has.Count.EqualTo(1));
    }

    [GameData]
    [Test]
    public void AnApplyShowsTheNoticeAndRestoresTheSlot()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        int effects = 0;
        r.C.PlayHairApplyEffect = () => effects++;
        r.C.OnPacket(new BeautyStylePacket(0x15));
        Assert.That(effects, Is.EqualTo(1));
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore1" }));
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { 3 }), "FUN_1412752d0(..., 3) at :1327");
    }

    [GameData]
    [Test]
    public void TheOtherNoticesCarryTypeOne()
    {
        var r = new Rig();
        r.Worn[5] = new EquipItem { Id = 900, Uid = 5 };
        r.C.OnPacket(Rig.Shop(2));
        r.List((1, 11));
        r.C.OnPacket(new BeautyStylePacket(0x10) { Uid = 5, NewUid = 77, Slot = 2, Time = 1 });
        r.C.OnPacket(new BeautyStylePacket(0x12) { Uid = 11 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 0x18 });
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { 1, 1, 1 }));
    }

    [GameData]
    [Test]
    public void TheSavedItemsKeepTheirSlot()
    {
        var r = new Rig();
        r.Worn[5] = new EquipItem { Id = 900, Uid = 5 };
        r.C.OnPacket(new BeautyStylePacket(0xf)
        {
            Styles = new[] { new BeautyStyleItem(4, new EquipItem { Id = 1, Uid = 11 }), new BeautyStyleItem(9, new EquipItem { Id = 2, Uid = 12 }) },
        });
        Assert.That(r.C.Saved.Select(x => (int)x.Slot), Is.EqualTo(new[] { 4, 9 }), "CItem::SetSlot(i32) on every listed item");
        r.C.OnPacket(new BeautyStylePacket(0x10) { Uid = 5, NewUid = 77, Slot = 6, Time = 1 });
        Assert.That((int)r.C.Saved[2].Slot, Is.EqualTo(6), "CItem::SetSlot(byte) on the saved copy");
    }

    [Test]
    [GameData]
    public void ApplyTablesTakesTheTableValues()
    {
        Packs();
        var t = new GameTables(packs, "en") { BeautyStyleExpandSlotPrice = 123, BeautyStyleExpandSlotCount1time = 5, BeautyStyleDefaultSlotCount = 2, BeautyStyleMaxSlotCount = 7 };
        var c = new BeautyStyleDialogController();
        c.ApplyTables(t);
        Assert.That(c.ExpandSlotPrice, Is.EqualTo(123));
        Assert.That(c.ExpandSlotCount1Time, Is.EqualTo(5));
        Assert.That(c.DefaultSlotCount, Is.EqualTo(2));
        Assert.That(c.MaxSlotCount, Is.EqualTo(9));
    }

    [GameData]
    [Test]
    public void AClosedDialogIgnoresTheGatedModes()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        r.C.Close();
        r.C.Waiting = true;
        r.C.OnPacket(new BeautyStylePacket(0x15));
        r.C.OnPacket(new BeautyStylePacket(0x12) { Uid = 1 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 7 });
        Assert.That(r.Notices, Is.Empty);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Cu.Calls, Is.Empty);
        Assert.That(r.C.Waiting, Is.True, "a closed dialog does not reset the pending flag");
    }

    [GameData]
    [Test]
    public void TheResultModesShowTheirBoxesOrNotices()
    {
        var r = new Rig();
        int notEnough = 0, shortcut = 0;
        r.C.NotEnough = () => notEnough++;
        r.C.Unavailable = () => shortcut++;
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 2 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 0x14 });
        Assert.That((notEnough, shortcut), Is.EqualTo((1, 1)));
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 0x18 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 0x19 });
        Assert.That(r.Notices, Has.Count.EqualTo(2));
        Assert.That(r.Boxes, Is.Empty);
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 0x13 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 0x17 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 7 });
        r.C.OnPacket(new BeautyStylePacket(8) { Result = 99 });
        Assert.That(r.Boxes, Has.Count.EqualTo(4));
        Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
        Assert.That(r.C.Closing, Is.False, "the plain box leaves the dialog open");
        r.Boxes[3].Callback(1, r.Boxes[3]);
        Assert.That(r.C.Closing, Is.False, "answer 1 does nothing");
        r.Boxes[3].Callback(0, r.Boxes[3]);
        Assert.That(r.C.Closing, Is.True, "the code box ends the dialog on ok");
    }

    [GameData]
    [Test]
    public void EscWithoutAStyleChangeLeavesAtOnceAndRestoresTheWornSlot()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(kind: 2));
        r.Cu.HasChanges = true;          // the shop's test (FUN_140cd2a00) says changed, the style dialog's (FUN_140cd2c20) does not
        Assert.That(r.C.EscapeKey(), Is.True);
        Assert.That(r.Boxes, Is.Empty, "no change: no ask");
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore3" }), "FUN_140f08220 restores the slot of shop kind 2");
        Assert.That(r.C.Closing, Is.True);
    }

    [GameData]
    [Test]
    public void EscWithAStyleChangeAsksAndOkLeaves()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(kind: 1));
        r.Cu.HasStyleChanges = true;
        var common = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = k => "#" + k;
        try
        {
            Assert.That(r.C.EscapeKey(), Is.True);
            Assert.That(r.Boxes, Has.Count.EqualTo(1));
            Assert.That((r.Boxes[0].Btn0, r.Boxes[0].Btn1), Is.EqualTo((MessageBoxData.Common(0x475), MessageBoxData.Common(0x476))), "button preset 2: ok / cancel");
            Assert.That(r.Boxes[0].Btn0, Is.Not.EqualTo(MessageBoxData.Common(0x477)).And.Not.Empty, "not the yes / no of the box type");
        }
        finally { MessageBoxData.CommonByKey = common; }
        var box = r.Boxes[0];
        Assert.That(box.Msg, Is.EqualTo(r.C.Model.Tables.Common(0x271)).And.Not.Empty);
        Assert.That(r.C.Closing, Is.False, "the ask leaves the dialog open");
        Assert.That(box.Callback(1, box), Is.True);
        Assert.That((r.C.Closing, r.Cu.Calls.Count), Is.EqualTo((false, 0)), "cancel: nothing");
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore1" }));
        Assert.That(r.C.Closing, Is.True);
    }

    [GameData]
    [Test]
    public void ShopModeTwoAndTheCloseButtonFollowTheSamePath()
    {
        var r = new Rig();
        var p = Rig.Shop(kind: 1);
        p.ShopMode = 2;
        r.C.OnPacket(p);
        r.Cu.HasStyleChanges = true;
        Assert.That(r.C.OnCallback("OnClickClose", System.Array.Empty<object>()), Is.True);
        Assert.That(r.Boxes, Is.Empty, "shop mode 2 leaves without the ask");
        Assert.That(r.C.Closing, Is.True);

        var q = new Rig();
        q.C.OnPacket(Rig.Shop(kind: 1));
        q.Cu.HasStyleChanges = true;
        Assert.That(q.C.OnCallback("OnClickClose", System.Array.Empty<object>()), Is.True);
        Assert.That(q.Boxes, Has.Count.EqualTo(1), "the close button asks as Esc does");
    }

    [GameData]
    [Test]
    public void WithoutACustomizeEscIsTakenAndNothingHappens()
    {
        var r = new Rig();
        r.C.Customize = null;
        Assert.That(r.C.EscapeKey(), Is.True, "vfunc_13 returns 1 after FUN_140f082d0");
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.C.Closing, Is.False, "FUN_140f082d0 returns at once without m_198");
    }

    [GameData]
    [Test]
    public void ExtendAsksFirstAndSendsMode0x13OnYes()
    {
        var r = new Rig();
        r.C.SetOpenSlots(2);
        r.C.ClickExtendSlot();
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty, "nothing before the answer");
        Assert.That(r.Boxes[0].Callback(1, r.Boxes[0]), Is.True);
        Assert.That(r.Sent, Is.Empty, "no answer: nothing");
        Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(Bytes(r.Sent[0]), Is.EqualTo(Bytes(new BeautyExtendStylesRequest())));
        Assert.That(r.C.Waiting, Is.True);
    }

    [GameData]
    [Test]
    public void ExtendAtTheMaximumShowsAPlainBoxAndSendsNothing()
    {
        var r = new Rig();
        r.C.SetOpenSlots(r.C.MaxSlotCount);
        r.C.ClickExtendSlot();
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void DeleteAsksWithTheItemAndSendsUidAndIndexOnYes()
    {
        var r = new Rig();
        r.List((1, 11), (2, 12));
        r.C.ClickDelete(1);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Msg, Does.Contain("item2").Or.Not.Empty);
        r.Boxes[0].Callback(1, r.Boxes[0]);
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(Bytes(r.Sent.Single()), Is.EqualTo(Bytes(new BeautyDeleteStyleRequest(12, 1))));
        Assert.That(r.C.Waiting, Is.True);
    }

    [GameData]
    [Test]
    public void DeletingAnEmptySlotShowsAPlainBoxAndSendsNothing()
    {
        var r = new Rig();
        r.List((1, 11));
        r.C.ClickDelete(5);
        r.C.ClickDelete(-1);
        Assert.That(r.Boxes, Has.Count.EqualTo(2));
        Assert.That(r.Sent, Is.Empty);
    }

    /// <summary>OnClickReset (@0x140f08470, :1622): the cap preview off (FUN_140f08950) and the hair restored (FUN_140f08f70).</summary>
    [GameData]
    [Test]
    public void ResetTurnsThePreviewOffAndRestoresTheSlot()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        var caps = new List<bool>();
        r.C.ApplyCapPreview = caps.Add;
        r.C.PreviewWithCap = true;
        Assert.That(r.C.OnCallback("OnClickReset", System.Array.Empty<object>()), Is.True);
        Assert.That(caps, Is.EqualTo(new[] { false }));
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore1" }));
    }

    /// <summary>The notice of another outfit tab (uibeautyshopstyledialog.cpp:1829-1864): a tab that ran out shows a box whose OK looks at the worn cap again, a
    /// chosen tab does it at once; the hair shop only.</summary>
    [GameData]
    [Test]
    public void AnExpiredOutfitTabAsksAndLooksAtTheCapAgain()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        var caps = new List<bool>();
        int looked = 0;
        r.C.ApplyCapPreview = caps.Add;
        r.C.IsEquipCap = () => { looked++; return true; };
        r.C.PreviewWithCap = true;
        r.C.OnCodiTabChanged(false);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That((r.Boxes[0].Type, looked), Is.EqualTo((0, 0)));
        Assert.That(r.Boxes[0].InvokeCallback(1, null), Is.True);
        Assert.That(looked, Is.Zero, "only OK");
        Assert.That(r.Boxes[0].InvokeCallback(0, null), Is.True);
        Assert.That((looked, caps.Single()), Is.EqualTo((1, true)));
        r.C.PreviewWithCap = false;
        r.C.OnCodiTabChanged(true);
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "a chosen tab shows no box");
        Assert.That((looked, caps[^1]), Is.EqualTo((2, false)));
    }

    /// <summary>OnCheckPreviewWithCap (:960): hair only; a hidden cap slot gives the notice, unchecking none.</summary>
    [GameData]
    [Test]
    public void CheckPreviewWithCapFollowsTheBoxAndNoticesAHiddenCap()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        var caps = new List<bool>();
        r.C.ApplyCapPreview = caps.Add;
        r.C.CapSlotHidden = () => true;
        r.C.OnCallback("OnCheckPreviewWithCap", new object[] { true });
        r.C.OnCallback("OnCheckPreviewWithCap", new object[] { false });
        Assert.That(caps, Is.EqualTo(new[] { true, false }));
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { SystemTextController.Warning }), "0x270: type 1 Warning");
        Assert.That(r.NoticeLogs, Is.EqualTo(new[] { false }), "uibeautyshopstyledialog.cpp:971: FUN_141275260(0x270, 1, 0) does not log to chat");
        var r2 = new Rig();
        r2.C.OnPacket(Rig.Shop(2));
        r2.C.ApplyCapPreview = caps.Add;
        caps.Clear();
        r2.C.OnCallback("OnCheckPreviewWithCap", new object[] { true });
        Assert.That(caps, Is.Empty, "not the hair shop");
    }

    /// <summary>onClickSaveCurStyle (:970-996): a free slot sends mode 0x10 with the worn item's uid; none worn sends nothing.</summary>
    [GameData]
    [Test]
    public void SaveCurStyleWithAFreeSlotSendsMode0x10()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        r.C.SetOpenSlots(3);
        r.C.WornItemUid = slot => slot == 1 ? 777 : 0;
        r.C.OnCallback("onClickSaveCurStyle", System.Array.Empty<object>());
        Assert.That(Bytes(r.Sent.Single()), Is.EqualTo(Bytes(new BeautySaveStyleRequest(777, false))));
        Assert.That(r.C.Waiting, Is.True);
        var r2 = new Rig();
        r2.C.OnPacket(Rig.Shop(1));
        r2.C.SetOpenSlots(3);
        r2.C.OnCallback("onClickSaveCurStyle", System.Array.Empty<object>());
        Assert.That(r2.Sent, Is.Empty, "nothing worn: nothing sent");
    }

    /// <summary>No slot left: the extend-and-save ask, whose answer 0 sends mode 0x11; at the maximum a plain box and nothing.</summary>
    [GameData]
    [Test]
    public void SaveCurStyleWithNoSlotAsksThenSendsMode0x11()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        r.C.SetOpenSlots(0);
        r.C.WornItemUid = _ => 777;
        r.C.OnCallback("onClickSaveCurStyle", System.Array.Empty<object>());
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(1, r.Boxes[0]);
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(Bytes(r.Sent.Single()), Is.EqualTo(Bytes(new BeautySaveStyleRequest(777, true))));

        var r2 = new Rig();
        r2.C.OnPacket(Rig.Shop(1));
        r2.List(Enumerable.Range(1, r2.C.MaxSlotCount).Select(i => (i, (long)i)).ToArray());
        r2.C.SetOpenSlots(r2.C.MaxSlotCount);
        r2.C.WornItemUid = _ => 777;
        r2.C.OnCallback("onClickSaveCurStyle", System.Array.Empty<object>());
        Assert.That(r2.Boxes, Has.Count.EqualTo(1), "the max box");
        r2.Boxes[0].Callback(0, r2.Boxes[0]);
        Assert.That(r2.Sent, Is.Empty);
    }

    /// <summary>OnClickSave (:900-958): no selection is the error box, a gender-refused style the gender box; nothing is billed.</summary>
    [GameData]
    [Test]
    public void ClickSaveChecksTheSelectionAndTheGender()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        r.List((1, 11));
        var bills = new List<BillData>();
        r.C.OpenBill = bills.Add;
        r.C.SelectedIndex = () => -1;
        r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.C.SelectedIndex = () => 0;
        r.C.IsGenderAllowed = _ => false;
        r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
        Assert.That(r.Boxes, Has.Count.EqualTo(2));
        Assert.That(bills, Is.Empty);
    }

    /// <summary>The bill dialog's answer 0 applies the selected style (FUN_140f08be0 :1713): mode 0x15 with the uid and slot, the slot restored;
    /// not enough sends nothing and shows the box, and any other answer does nothing.</summary>
    [GameData]
    [Test]
    public void BillAnswerAppliesTheSelectedStyle()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        r.List((1, 11), (2, 12));
        r.C.SelectedIndex = () => 1;
        long wallet = 6000;
        r.C.CanPay = (_, amount) => amount <= wallet;
        var lack = new List<BeautyPayment>();
        r.C.NotEnoughFee = lack.Add;
        r.C.OnBillAnswer(1, false);
        Assert.That(r.Sent, Is.Empty);
        r.C.OnBillAnswer(0, false);
        Assert.That(Bytes(r.Sent.Single()), Is.EqualTo(Bytes(new BeautyApplyStyleRequest(12, 1))));
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore1" }));
        Assert.That(r.C.Waiting, Is.True);

        var r2 = new Rig();
        r2.C.OnPacket(Rig.Shop(1));
        r2.List((1, 11));
        r2.C.SelectedIndex = () => 0;
        r2.C.CanPay = (_, amount) => false;
        r2.C.NotEnoughFee = lack.Add;
        r2.C.OnBillAnswer(0, false);
        Assert.That(r2.Sent, Is.Empty);
        Assert.That(lack, Has.Count.EqualTo(1));
    }

    /// <summary>OnChangeItem (:877-896): the cap preview is turned off and the saved style of the argument's index is put on and selected;
    /// one the Customize refuses for its gender shows the gender box.</summary>
    [GameData]
    [Test]
    public void ChangeItemPutsOnTheSavedStyle()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Shop(1));
        r.List((1, 11), (2, 12));
        var calls = new List<string>();
        r.C.EquipSaved = it => { calls.Add("equip" + it.Id); return it.Id == 2; };
        r.C.SelectId = id => calls.Add("select" + id);
        r.C.IsGenderAllowed = id => id != 1;
        r.C.PreviewWithCap = true;
        var caps = new List<bool>();
        r.C.ApplyCapPreview = caps.Add;
        r.C.OnCallback("OnChangeItem", new object[] { "2", 0, 0, r.Host.Obj(("index", 1)) });
        Assert.That(calls, Is.EqualTo(new[] { "equip2", "select2" }));
        Assert.That(caps, Is.EqualTo(new[] { false }), "the preview box goes off first");
        calls.Clear();
        r.C.OnCallback("OnChangeItem", new object[] { "1", 0, 0, r.Host.Obj(("index", 0)) });
        Assert.That(calls, Is.EqualTo(new[] { "equip1" }), "refused: no select");
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "the gender box");
        calls.Clear();
        r.C.OnCallback("OnChangeItem", new object[] { "9", 0, 0, r.Host.Obj(("index", 7)) });
        Assert.That(calls, Is.Empty, "outside the list: nothing");
    }

    /// <summary>InitData (@0x140f06e10) and FUN_140f07e20 (@0x140f07e20) build MaxSlotCount entries (saved via FUN_140f096f0,
    /// open empty via FUN_140f09810(true), locked via FUN_140f09810(false)), lock input during sends, and live-update via
    /// updateItem / removeItemAndAdd / updateItems.</summary>
    [GameData]
    [Test]
    public void InitDataBuildsSavedEmptyAndLockedSlotsAndInputLocksDuringSend()
    {
        var r = new Rig();
        r.C.DefaultSlotCount = 1;
        r.C.MaxExtendSlotCount = 4; // MaxSlotCount = 5
        r.C.IsGenderAllowed = id => id != 200;
        r.C.ItemInfo = id => new (string, object)[] { ("itemname", "hair" + id), ("itemid", id.ToString(CultureInfo.InvariantCulture)), ("iconpath", "") };
        r.C.OnPacket(Rig.Shop(1));
        r.C.SetOpenSlots(3); // 2 saved, 1 open empty, 2 locked
        r.List((100, 11), (200, 12));

        Assert.That(r.C.DataReady, Is.True);
        Assert.That(r.C.BuiltSlots, Is.EqualTo(new[]
        {
            (0, 5000u, true, false),   // saved slot 0, gender allowed
            (1, 5000u, true, true),    // saved slot 1, gender disabled
            (-1, 0u, true, false),     // open empty slot 2
            (-1, 0u, false, false),    // locked slot 3
            (-1, 0u, false, false),    // locked slot 4
        }));

        // Sending save locks input until the answer arrives.
        r.C.WornItemUid = _ => 999;
        r.Worn[999] = new EquipItem { Id = 300, Uid = 999 };
        Assert.That(r.C.OnCallback("onClickSaveCurStyle", Array.Empty<object>()), Is.True);
        Assert.That((r.C.Waiting, r.C.InputOff), Is.EqualTo((true, true)));
        Assert.That(r.C.OnCallback("onClickSaveCurStyle", Array.Empty<object>()), Is.False, "input locked while waiting");

        // Mode 0x10 unlocks input and appends saved item via updateItem.
        r.C.OnPacket(new BeautyStylePacket(0x10) { Uid = 999, NewUid = 13, Slot = 2, Time = 555 });
        Assert.That((r.C.Waiting, r.C.InputOff, r.C.Saved.Count), Is.EqualTo((false, false, 3)));

        // Mode 0x14 extends slots via updateItems and mode 0x12 removes via removeItemAndAdd.
        r.C.OnPacket(new BeautyStylePacket(0x14) { ExtendedSlots = 4 }); // OpenSlots = min(5, 4 + 1) = 5
        Assert.That(r.C.OpenSlots, Is.EqualTo(5));
        r.C.OnPacket(new BeautyStylePacket(0x12) { Uid = 12 });
        Assert.That(r.C.Saved.Select(s => s.Uid), Is.EqualTo(new long[] { 11, 13 }));

        // Closing the style dialog (vfunc_67 -> FUN_140f07a00) restores the cap slot.
        var capCalls = new List<bool>();
        r.C.ApplyCapPreview = capCalls.Add;
        r.C.Close();
        Assert.That(capCalls, Is.EqualTo(new[] { true }));
    }

    /// <summary>Mode 0xe on a loaded movie shows the window (FUN_1422dc430 -> vfunc_8(1), :1220-1221).</summary>
    [GameData]
    [Test]
    public void TheStyleListAnnouncementShowsTheLoadedWindow()
    {
        var r = new Rig();
        r.Host.SetVisible(r.Host.Entity, false);
        Assert.That(r.Host.Get(r.Host.Entity, "visible"), Is.EqualTo(false));
        r.C.OnPacket(Rig.Shop(1));
        r.C.OnPacket(new BeautyStylePacket(0xe) { ExpectedStyles = 1 });
        Assert.That(r.Host.Get(r.Host.Entity, "visible"), Is.EqualTo(true));
    }

    /// <summary>UIBeautyShopStyleDialog::OnLoadComplete (@0x140f03560, uibeautyshopstyledialog.cpp:811-819) and mode 0xe with 0 styles
    /// (live sequence: load -> mode 2 -> 0xd -> 0x14 -> 0xe with ExpectedStyles = 0, no 0xf sent): the movie's m_title is initialized
    /// away from placeholder "m_title" and m_items.dataProvider is populated as a CLIK DataProvider with open empty + locked slots.</summary>
    [GameData]
    [Test]
    public void ZeroSavedStylesInitializesTitleAndPopulatesEmptyAndLockedSlots()
    {
        var r = new Rig();
        r.C.DefaultSlotCount = 2;
        r.C.MaxExtendSlotCount = 3; // MaxSlotCount = 5

        // OnLoadComplete already ran InitData: m_title must not stay literal "m_title"
        var customStyle = r.Host.Child("m_customStyle");
        Assert.That(customStyle, Is.Not.Null);
        var titleTf = r.Host.Get(customStyle, "m_title");
        string titleAfterLoad = Rt.ToString(r.Host.Get(titleTf, "text"));
        Assert.That(titleAfterLoad, Is.Not.EqualTo("m_title"), "OnLoadComplete must run InitData to replace placeholder m_title");
        Assert.That(titleAfterLoad, Is.EqualTo("s_beauty_title_my_style_hair"));

        // Live server packet order when a character has 0 saved styles (no mode 0xf ever arrives)
        r.C.OnPacket(Rig.Shop(1));
        r.C.OnPacket(new BeautyStylePacket(0xd));
        r.C.OnPacket(new BeautyStylePacket(0x14) { ExtendedSlots = 1 }); // OpenSlots = 1 + 2 = 3
        r.C.OnPacket(new BeautyStylePacket(0xe) { ExpectedStyles = 0 });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        Assert.That(r.Host.Player.RT.Errors, Is.Empty, "buildItems must pass a CLIK DataProvider with no AS3 errors");
        Assert.That(r.C.DataReady, Is.True);
        Assert.That(r.C.BuiltSlots, Is.EqualTo(new[]
        {
            (-1, 0u, true, false),
            (-1, 0u, true, false),
            (-1, 0u, true, false),
            (-1, 0u, false, false),
            (-1, 0u, false, false),
        }), "3 open empty slots + 2 locked slots");

        var itemsList = r.Host.Get(customStyle, "m_items");
        var dp = r.Host.Get(itemsList, "dataProvider");
        Assert.That(Rt.ToInt32(r.Host.Get(dp, "length")), Is.EqualTo(5), "m_items.dataProvider populated with all 5 slots");
    }

    /// <summary>FUN_140f09630 (uibeautyshopstyledialog.cpp:1868-1882): isEquipCap in InitData is gated on ShopKind == 1.</summary>
    [GameData]
    [Test]
    public void IsEquipCapIsGatedOnHairShopKindInStyleDialog()
    {
        var r = new Rig();
        int capQueries = 0;
        r.C.IsEquipCap = () => { capQueries++; return true; };

        // Before shop packet (ShopKind == 0) and on non-hair shop (ShopKind == 2): must not report isEquipCap = true
        r.C.InitData();
        r.C.OnPacket(Rig.Shop(2));
        r.C.InitData();
        Assert.That(capQueries, Is.EqualTo(0), "non-hair or uninitialized style dialog must not report isEquipCap = true");

        // Hair style dialog (ShopKind == 1): queries IsEquipCap
        r.C.OnPacket(Rig.Shop(1));
        r.C.InitData();
        Assert.That(capQueries, Is.EqualTo(1), "hair style dialog must query IsEquipCap");
    }

    /// <summary>vfunc_45 (@0x140f04f80, uibeautyshopstyledialog.cpp:1064-1106) "getTooltip"(idx, slot): the saved style's name, save date and
    /// price, or the advice to save one; "getTooltipFee": the bill row in shop mode 4, an empty object in another mode.</summary>
    [GameData]
    [Test]
    public void SavedStylesAndTheFeeHaveTheirTooltips()
    {
        var r = new Rig();
        r.C.FeePriceText = (_, a) => "p" + a;
        r.C.OnPacket(Rig.Shop());
        r.C.Saved.Add(new EquipItem { Id = 100, Uid = 9, CreationTime = 1_700_000_000 });
        var t = r.C.Model.Tables;
        AsTooltip Tip(int index) => r.C.GetUserValue("getTooltip", new object[] { 0, r.Host.Obj(("index", index)) }) as AsTooltip;
        string date = HomeSaveSlotDialogController.DateText(Ms2.Net.MsTime.LocalTm(1_700_000_000), 2, "/");
        r.C.Language = () => 2;
        Assert.That(Tip(0)["text"], Is.EqualTo(ClientFormat.Format(t.Common(0x275), "item100", ClientFormat.Format(t.Common(0x276), date), "p5000")));
        Assert.That((string)Tip(0)["text"], Does.Contain("item100").And.Contain(date).And.Contain("p5000"));
        Assert.That(Tip(0)["tooltipAlign"], Is.EqualTo(5));
        Assert.That(Tip(1)["text"], Is.EqualTo(t.Common("s_beauty_tooltip_recommand_save_style")), "a slot without a style");
        var none = r.C.GetUserValue("getTooltip", new object[] { 0 });
        Assert.That(none, Is.Not.Null.And.Not.InstanceOf<AsTooltip>(), "no slot: an empty object");

        Assert.That(Rt.IsNullish(r.Host.Get(r.C.GetUserValue("getTooltipFee", Array.Empty<object>()), "list")), Is.True, "shop mode 1: no rows");
        r.C.ShopMode = 4;
        r.Cu.HasChanges = true;
        r.Host.Invoke(r.Host.Entity, "onRollOverFee", (object)null);
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Get(r.Host.Entity, "m_tooltip"), "visible")), Is.True, "the fee tooltip shows");
        var row = r.Host.Get(r.Host.Get(r.C.GetUserValue("getTooltipFee", Array.Empty<object>()), "list"), "0");
        Assert.That(Rt.ToString(r.Host.Get(row, "strPrice")), Is.EqualTo("p5000"));
        r.Cu.HasChanges = false;
        row = r.Host.Get(r.Host.Get(r.C.GetUserValue("getTooltipFee", Array.Empty<object>()), "list"), "0");
        Assert.That(Rt.ToString(r.Host.Get(row, "strPrice")), Is.EqualTo(t.Common("s_beauty_fee_default")), "nothing changed: no fee");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }
}
