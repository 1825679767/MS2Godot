using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Layouts from OnItemFusion (scenestategame.cpp:5906), UIItemMergeOptionDialog (:799-1020),
/// CItemMergeOptionProxy::Read (itemmergeoptiontable.cpp:245) and CItemBreakManager (itembreakmanager.cpp:321-451).</summary>
public class ItemMergeDismantleTests {
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());
    static byte[] WriteOut(IOutPacket p) {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    [Test] public void OpcodesMatchTheClientTable() {
        Assert.That(((ushort)Inbound.ItemMerge, (ushort)Inbound.ItemDismantle, (ushort)Outbound.ItemMerge, (ushort)Outbound.ItemDismantle),
            Is.EqualTo(((ushort)0x74, (ushort)0x96, (ushort)0x3F, (ushort)0x5A)));
    }

    [Test] public void MergeInfoModeReadsSubModes() {
        var w = new ByteWriter(); w.WriteByte(0); w.WriteByte(0);
        var r = Reader(w); var p = ItemMergePacket.Read(r);
        Assert.That((p.Mode, p.Sub, r.Available), Is.EqualTo(((byte)0, (byte)0, 0)));
        w = new ByteWriter(); w.WriteByte(0); w.WriteByte(2); w.WriteInt(11000001);
        r = Reader(w); p = ItemMergePacket.Read(r);
        Assert.That((p.Sub, p.ItemId, r.Available), Is.EqualTo(((byte)2, 11000001, 0)));
        w = new ByteWriter(); w.WriteByte(0); w.WriteByte(1); w.WriteInt(5); w.WriteLong(777); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3);
        r = Reader(w); p = ItemMergePacket.Read(r);
        Assert.That((p.ItemId, p.Uid, p.Normal, p.Special, p.Value, r.Available), Is.EqualTo((5, 777L, 1, 2, 3, 0)));
    }

    [Test] public void MergeMaterialListAndChoiceModes() {
        var w = new ByteWriter(); w.WriteByte(1); w.WriteInt(2); w.WriteLong(10); w.WriteLong(11);
        var r = Reader(w); var p = ItemMergePacket.Read(r);
        Assert.That((p.Materials, r.Available), Is.EqualTo((new long[] { 10, 11 }, 0)));
        w = new ByteWriter(); w.WriteByte(4); w.WriteInt(7); w.WriteInt(8); w.WriteInt(9);
        r = Reader(w); p = ItemMergePacket.Read(r);
        Assert.That((p.Normal, p.Special, p.Value, r.Available), Is.EqualTo((7, 8, 9, 0)));
    }

    [Test] public void MergeOptionProxyReadsInTheClientsOrder() {
        var w = new ByteWriter(); w.WriteByte(2);
        w.WriteLong(5000);
        w.WriteByte(2); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); w.WriteInt(5); w.WriteInt(6);
        w.WriteInt(2); w.WriteInt(100); w.WriteInt(200);
        w.WriteInt(1); w.WriteShort(9); w.WriteInt(10); w.WriteInt(20);
        w.WriteInt(1); w.WriteShort(8); w.WriteInt(30); w.WriteInt(40);
        var r = Reader(w); var p = ItemMergePacket.Read(r);
        Assert.That(r.Available, Is.EqualTo(0));
        var x = p.Proxy;
        Assert.That((x.Meso, x.Ingredients.Length, x.Ingredients[1], x.Values), Is.EqualTo((5000L, 2, new MergeIngredient(4, 5, 6), new[] { 100, 200 })));
        Assert.That((x.Normal[0], x.Special[0]), Is.EqualTo((new MergeOptionRange(9, 10, 20), new MergeOptionRange(8, 30, 40))));
    }

    [Test] public void MergeResultModesReadTheErrorAndUid() {
        var w = new ByteWriter(); w.WriteByte(5); w.WriteShort(0); w.WriteLong(99);
        var r = Reader(w); var p = ItemMergePacket.Read(r);
        Assert.That((p.Error, p.Uid), Is.EqualTo(((ushort)0, 99L)));
        w = new ByteWriter(); w.WriteByte(5); w.WriteShort(3);
        r = Reader(w); p = ItemMergePacket.Read(r);
        Assert.That((p.Error, r.Available), Is.EqualTo(((ushort)3, 0)));
        w = new ByteWriter(); w.WriteByte(6); w.WriteLong(42);
        p = ItemMergePacket.Read(Reader(w));
        Assert.That(p.Uid, Is.EqualTo(42L));
    }

    [Test] public void MergeRequestsEncodeLikeTheDialogs() {
        Assert.That(WriteOut(ItemMergeRequest.Info()), Is.EqualTo(new byte[] { 0 }));
        var w = new ByteWriter(); w.WriteByte(1); w.WriteLong(5);
        Assert.That(WriteOut(ItemMergeRequest.Selection(5)), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
        foreach (var (req, mode) in new[] { (ItemMergeRequest.Preview(5, 6), (byte)2), (ItemMergeRequest.Merge(5, 6), (byte)3),
                     (ItemMergeRequest.Revert(5, 6), (byte)6), (ItemMergeRequest.Material(5, 6), (byte)7) }) {
            w = new ByteWriter(); w.WriteByte(mode); w.WriteLong(5); w.WriteLong(6);
            Assert.That(WriteOut(req), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()), $"mode {mode}");
            Assert.That(req.Op, Is.EqualTo(Outbound.ItemMerge));
        }
        Assert.That(WriteOut(ItemMergeRequest.ChoiceOf(2)), Is.EqualTo(new byte[] { 4, 2 }));
    }

    [Test] public void Gms2MergePacketsReadShiftedModesAndOptionRates() {
        // GMS2 mode 0 = Stage (material uids)
        var w = new ByteWriter(); w.WriteByte(0); w.WriteInt(2); w.WriteLong(10); w.WriteLong(11);
        var r = Reader(w); var p = ItemMergePacket.Read(r, ProtocolProfile.Gms2);
        Assert.That((p.IsGms2, p.IsMaterials, p.Materials, r.Available), Is.EqualTo((true, true, new long[] { 10, 11 }, 0)));

        // GMS2 mode 1 = Select (a list of steps, each: meso, step, ingredients, values, normal + special ranges with 2x f32 rates)
        w = new ByteWriter(); w.WriteByte(1);
        w.WriteInt(1);   // the list's count
        w.WriteLong(125000); w.WriteInt(1);
        w.WriteByte(1); w.WriteInt(0); w.WriteInt(101); w.WriteInt(50);
        w.WriteInt(0);
        w.WriteInt(1); w.WriteShort(4); w.WriteInt(3); w.WriteInt(7); w.WriteFloat(0f); w.WriteFloat(0f);
        w.WriteInt(1); w.WriteShort(21); w.WriteInt(0); w.WriteInt(0); w.WriteFloat(0.01f); w.WriteFloat(0.025f);
        r = Reader(w); p = ItemMergePacket.Read(r, ProtocolProfile.Gms2);
        Assert.That((p.IsPreview, r.Available), Is.EqualTo((true, 0)));
        Assert.That((p.Proxy.Step, p.Proxy.Meso), Is.EqualTo((1, 125000L)));
        Assert.That(p.Proxy.Ingredients, Is.EqualTo(new[] { new MergeIngredient(0, 101, 50) }));
        Assert.That(p.Proxy.Normal, Is.EqualTo(new[] { new MergeOptionRange(4, 3, 7, 0f, 0f) }));
        Assert.That(p.Proxy.Special, Is.EqualTo(new[] { new MergeOptionRange(21, 0, 0, 0.01f, 0.025f) }));

        // GMS2 mode 3 = Empower/Error (err 0 + uid, or err != 0), mode 4 = Remove (uid)
        w = new ByteWriter(); w.WriteByte(3); w.WriteShort(0); w.WriteLong(99);
        r = Reader(w); p = ItemMergePacket.Read(r, ProtocolProfile.Gms2);
        Assert.That((p.IsResult, p.Error, p.Uid, r.Available), Is.EqualTo((true, (ushort)0, 99L, 0)));
        w = new ByteWriter(); w.WriteByte(3); w.WriteShort(2);
        r = Reader(w); p = ItemMergePacket.Read(r, ProtocolProfile.Gms2);
        Assert.That((p.IsResult, p.Error, r.Available), Is.EqualTo((true, (ushort)2, 0)));
        w = new ByteWriter(); w.WriteByte(4); w.WriteLong(42);
        r = Reader(w); p = ItemMergePacket.Read(r, ProtocolProfile.Gms2);
        Assert.That((p.IsRevert, p.Uid, r.Available), Is.EqualTo((true, 42L, 0)));
    }

    /// <summary>GMS2_64 @0x140da4610: the preview is a list with an entry per merge step; price, ingredients and ranges shown
    /// are those of step 1.</summary>
    [Test] public void TheGms2PreviewOfSeveralStepsShowsTheFirstStep() {
        var w = new ByteWriter(); w.WriteByte(1); w.WriteInt(2);
        for (int step = 2; step >= 1; step--) {
            w.WriteLong(1000 * step); w.WriteInt(step);
            w.WriteByte(1); w.WriteInt(40100000 + step); w.WriteInt(0); w.WriteInt(step);
            w.WriteInt(1); w.WriteInt(step);
            w.WriteInt(1); w.WriteShort(4); w.WriteInt(step); w.WriteInt(9); w.WriteFloat(0f); w.WriteFloat(0f);
            w.WriteInt(0);
        }
        var r = Reader(w); var p = ItemMergePacket.Read(r, ProtocolProfile.Gms2);
        Assert.That((r.Available, p.Proxy.Step, p.Proxy.Meso), Is.EqualTo((0, 1, 1000L)));
        Assert.That(p.Proxy.Ingredients, Is.EqualTo(new[] { new MergeIngredient(40100001, 0, 1) }));
        Assert.That(p.Proxy.Normal, Is.EqualTo(new[] { new MergeOptionRange(4, 1, 9) }));
    }

    [Test] public void Gms2MergeRequestsShiftModesAndSkipInfoAndChoice() {
        static byte[] WriteProfile(ItemMergeRequest req, ProtocolProfile profile) {
            var w = new ByteWriter(); req.Write(w, profile);
            return w.Buffer.AsSpan(0, w.Length).ToArray();
        }
        Assert.That(ItemMergeRequest.Info().SentOn(ProtocolProfile.Gms2), Is.False);
        Assert.That(ItemMergeRequest.ChoiceOf(1).SentOn(ProtocolProfile.Gms2), Is.False);
        Assert.That(ItemMergeRequest.Info().SentOn(ProtocolProfile.Kms2525), Is.True);
        Assert.That(ItemMergeRequest.ChoiceOf(1).SentOn(ProtocolProfile.Kms2525), Is.True);

        var w = new ByteWriter(); w.WriteByte(0); w.WriteLong(5);
        Assert.That(WriteProfile(ItemMergeRequest.Selection(5), ProtocolProfile.Gms2), Is.EqualTo(w.ToArray()));
        w = new ByteWriter(); w.WriteByte(1); w.WriteLong(5); w.WriteLong(6);
        Assert.That(WriteProfile(ItemMergeRequest.Preview(5, 6), ProtocolProfile.Gms2), Is.EqualTo(w.ToArray()));
        w = new ByteWriter(); w.WriteByte(2); w.WriteLong(5); w.WriteLong(6);
        Assert.That(WriteProfile(ItemMergeRequest.Merge(5, 6), ProtocolProfile.Gms2), Is.EqualTo(w.ToArray()));
        w = new ByteWriter(); w.WriteByte(4); w.WriteLong(5); w.WriteLong(6);
        Assert.That(WriteProfile(ItemMergeRequest.Revert(5, 6), ProtocolProfile.Gms2), Is.EqualTo(w.ToArray()));
        w = new ByteWriter(); w.WriteByte(5); w.WriteLong(5); w.WriteLong(6);
        Assert.That(WriteProfile(ItemMergeRequest.Material(5, 6), ProtocolProfile.Gms2), Is.EqualTo(w.ToArray()));
    }

    [Test] public void DismantleSlotModesRead() {
        var w = new ByteWriter(); w.WriteByte(1); w.WriteLong(900); w.WriteShort(4); w.WriteInt(3);
        var r = Reader(w); var p = ItemDismantlePacket.Read(r);
        Assert.That((p.Slots[0], r.Available), Is.EqualTo((new DismantleSlot(4, 900, 3), 0)));
        w = new ByteWriter(); w.WriteByte(2); w.WriteLong(900);
        Assert.That(ItemDismantlePacket.Read(Reader(w)).Uid, Is.EqualTo(900L));
        w = new ByteWriter(); w.WriteByte(3); w.WriteByte(2); w.WriteInt(77);
        var r2 = Reader(w);
        Assert.That((ItemDismantlePacket.Read(r2).Type, r2.Available), Is.EqualTo(((byte)2, 4)), "type 2 reads nothing after the type (:3000)");
        // type 1: vfunc_84 reads u32 count then (i32 id, i32 amount) pairs (uiinventorydialog.cpp:2720), amount 0 rows included
        w = new ByteWriter(); w.WriteByte(3); w.WriteByte(1); w.WriteInt(2);
        w.WriteInt(20000001); w.WriteInt(5); w.WriteInt(20000002); w.WriteInt(0); w.WriteInt(999);
        r2 = Reader(w); var d = ItemDismantlePacket.Read(r2);
        Assert.That((d.Type, d.Rewards, r2.Available), Is.EqualTo(((byte)1, new[] { new DismantleReward(20000001, 5), new DismantleReward(20000002, 0) }, 4)));
        // a count past the bytes left is bounded
        w = new ByteWriter(); w.WriteByte(3); w.WriteByte(1); w.WriteInt(int.MaxValue); w.WriteInt(1); w.WriteInt(2);
        Assert.That(ItemDismantlePacket.Read(Reader(w)).Rewards, Has.Length.EqualTo(1));
        w = new ByteWriter(); w.WriteByte(4); w.WriteInt(1);
        Assert.That(ItemDismantlePacket.Read(Reader(w)).Result, Is.EqualTo(1));
    }

    [Test] public void DismantlePreviewAndListModesRead() {
        var w = new ByteWriter(); w.WriteByte(5); w.WriteInt(2);
        w.WriteInt(20000001); w.WriteInt(1); w.WriteInt(3); w.WriteInt(20000002); w.WriteInt(2); w.WriteInt(4);
        var r = Reader(w); var p = ItemDismantlePacket.Read(r);
        Assert.That((p.Previews[1], r.Available), Is.EqualTo((new DismantlePreview(20000002, 2, 4), 0)));
        w = new ByteWriter(); w.WriteByte(6); w.WriteInt(2);
        w.WriteShort(0); w.WriteLong(11); w.WriteInt(1); w.WriteShort(5); w.WriteLong(12); w.WriteInt(9);
        r = Reader(w); p = ItemDismantlePacket.Read(r);
        Assert.That((p.Slots[1], r.Available), Is.EqualTo((new DismantleSlot(5, 12, 9), 0)));
    }

    [Test] public void DismantleRequestsEncodeLikeTheManager() {
        Assert.That(WriteOut(ItemDismantleRequest.SetMode(2)), Is.EqualTo(new byte[] { 0, 2 }));
        var w = new ByteWriter(); w.WriteByte(1); w.WriteInt(7); w.WriteLong(900); w.WriteInt(3);
        Assert.That(WriteOut(ItemDismantleRequest.AddItem(900, 3, 7)), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
        w = new ByteWriter(); w.WriteByte(2); w.WriteLong(900);
        Assert.That(WriteOut(ItemDismantleRequest.RemoveItem(900)), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(WriteOut(ItemDismantleRequest.Start()), Is.EqualTo(new byte[] { 3 }));
        Assert.That(WriteOut(ItemDismantleRequest.Options(1, 0)), Is.EqualTo(new byte[] { 6, 1, 0 }));
        Assert.That(ItemDismantleRequest.Start().Op, Is.EqualTo(Outbound.ItemDismantle));
    }

    [Test] public void ResultTalkRequestEncodesBothLayouts() {
        var w = new ByteWriter(); w.WriteByte(6); w.WriteInt(1234); w.WriteInt(7); w.WriteShort(0xca); w.WriteShort(9);
        Assert.That(WriteOut(new ItemMergeResultTalkRequest(true, 1234, 7, 9)), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(WriteOut(new ItemMergeResultTalkRequest(false, 0, 7, 9)), Is.EqualTo(new byte[] { 4, 0xca, 0, 9, 0 }));
        Assert.That(new ItemMergeResultTalkRequest(false, 0, 0, 0).Op, Is.EqualTo(Outbound.NpcTalk));
    }
}
