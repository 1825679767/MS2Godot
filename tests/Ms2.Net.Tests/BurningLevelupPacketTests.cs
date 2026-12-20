using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The burning level-up event (GameEventBurningLevelup::vfunc_4 @0x1403d2800, commonfiles/gameevent.cpp:6042, then
/// BurningLevelupContext::Read @0x140404920, gameeventcontext.cpp:2022): the base id, the event id, the end time, the begin and end
/// levels (i32 read as u16), the bonus, the effect, four string keys, the name tag symbol, the target jobs, the reward items and the
/// optional jumping item block. The old code skipped the body without keeping it. The widget's reward request
/// (UIBurningEventWidgetDialog vfunc_86 @0x140c5a930) is EventReward 0x0f and the event id; the replies each running event reads
/// (FUN_140ce7250 @0x140ce7250) are 0x0f with no body and 0x11 with the event id.</summary>
public class BurningLevelupPacketTests {
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());
    static byte[] Bytes(ByteWriter w) => w.Buffer.AsSpan(0, w.Length).ToArray();

    static void Item(ByteWriter w, int id, int rank, int count) => new GuildStorageItem(id, rank, count, false, true, false, false).Write(w);

    static ByteWriter Entry(bool jumping) {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("BurningLevelup");
        w.WriteInt(9);                                          // the base id
        w.WriteInt(1200); w.WriteLong(1_800_000_000L);
        w.WriteInt(0x1_0014); w.WriteInt(50);                   // begin level 20 (the high half is dropped), end level 50
        w.WriteInt(2); w.WriteInt(70000123);
        w.WriteUnicodeString("s_set"); w.WriteUnicodeString("s_set_bottom"); w.WriteUnicodeString("s_desc"); w.WriteUnicodeString("s_title");
        w.WriteShort(-3);                                       // the symbol (kept as read; compared as u16)
        w.WriteShort(2); w.WriteInt(10); w.WriteInt(20);
        w.WriteInt(2); Item(w, 20000001, 3, 1); Item(w, 20000002, 1, 5);
        w.WriteBool(jumping);
        if (jumping) {
            Item(w, 30000001, 4, 1);
            w.WriteInt(0x1_001e); w.WriteInt(2000062);          // target level 30
            w.WriteUnicodeString("s_jump_desc"); w.WriteUnicodeString("s_jump_notify"); w.WriteUnicodeString("s_jump_done");
        }
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        return w;
    }

    [Test] public void TheEventKeepsEveryFieldAndTheNextEntryIsStillRead() {
        var m = GameEventMessage.Read(Reader(Entry(true)));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        var e = (BurningLevelupEvent) m.EventContexts[0];
        Assert.That((e.Id, e.EventId, e.EndTime, e.BeginLevel, e.EndLevel, e.BurningBonus, e.AdditionalEffectId),
            Is.EqualTo((9, 1200, 1_800_000_000L, 20, 50, 2, 70000123)));
        Assert.That((e.SetCharacterPopupKey, e.SetCharacterPopupBottomKey, e.DescPopupKey, e.RewardUiTitleKey),
            Is.EqualTo(("s_set", "s_set_bottom", "s_desc", "s_title")));
        Assert.That(e.EquipNametagSymbolId, Is.EqualTo((short) -3));
        Assert.That(e.Targets, Is.EqualTo(new[] { 10, 20 }));
        Assert.That(e.RewardItems.Select(i => (i.ItemId, i.Rank, i.Count)), Is.EqualTo(new[] { (20000001, 3, 1), (20000002, 1, 5) }));
        Assert.That(e.JumpingItem is { } j ? (j.ItemId, j.Rank, j.Count) : default, Is.EqualTo((30000001, 4, 1)));
        Assert.That((e.TargetLevel, e.TutorialEndFieldId), Is.EqualTo((30, 2000062)));
        Assert.That((e.JumpingItemDescPopupKey, e.JumpingItemNotifyKey, e.JumpingCompleteKey), Is.EqualTo(("s_jump_desc", "s_jump_notify", "s_jump_done")));
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void WithoutTheJumpingBlockTheTargetLevelFieldAndKeysAreEmpty() {
        var m = GameEventMessage.Read(Reader(Entry(false)));
        Assert.That(m.Truncated, Is.False);
        var e = (BurningLevelupEvent) m.EventContexts[0];
        Assert.That((e.JumpingItem, e.TargetLevel, e.TutorialEndFieldId), Is.EqualTo(((GuildStorageItem?) null, 0, 0)));
        Assert.That((e.JumpingItemDescPopupKey, e.JumpingItemNotifyKey, e.JumpingCompleteKey), Is.EqualTo(("", "", "")));
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void TheRewardRequestIsTheEventRewardModeAndTheEventId() {
        var w = new ByteWriter();
        new BurningLevelupRewardRequest(1200).Write(w);
        Assert.That(Bytes(w), Is.EqualTo(new byte[] { 0x0f, 0xb0, 0x04, 0, 0 }), "u8 0x0f, i32 event id");
        Assert.That(new BurningLevelupRewardRequest(1).Op, Is.EqualTo(Outbound.EventReward));
    }

    [Test] public void TheRepliesAreTheRewardTakenAndTheJumpingItemOnly() {
        var w = new ByteWriter(); w.WriteByte(0x0f);
        Assert.That(BurningLevelupReply.Read(Reader(w)), Is.EqualTo(new BurningLevelupReply(0x0f, 0)));
        w = new ByteWriter(); w.WriteByte(0x11); w.WriteInt(1200);
        Assert.That(BurningLevelupReply.Read(Reader(w)), Is.EqualTo(new BurningLevelupReply(0x11, 1200)));
        foreach (byte other in new byte[] { 0, 2, 0x10, 0x13 }) {
            w = new ByteWriter(); w.WriteByte(other); w.WriteInt(1200);
            Assert.That(BurningLevelupReply.Read(Reader(w)), Is.Null, $"type {other:x}");
        }
    }
    // the character list's pick box OK (UICharacterListDialog::SendEventReward @0x1418f00b0) is EventReward 0x10 and the character id
    // (i64); the login server's answer (CSceneStateMulti::OnEventReward @0x141750050, kind 0x10) carries the picked character id
    [Test] public void ThePickRequestAndItsAnswerAreMode0x10AndTheCharacterId() {
        var w = new ByteWriter();
        new BurningLevelupPickRequest(0x0102030405L).Write(w);
        Assert.That(Bytes(w), Is.EqualTo(new byte[] { 0x10, 0x05, 0x04, 0x03, 0x02, 0x01, 0, 0, 0 }), "u8 0x10, i64 character id");
        Assert.That(new BurningLevelupPickRequest(1).Op, Is.EqualTo(Outbound.EventReward));
        w = new ByteWriter(); w.WriteByte(0x10); w.WriteLong(5_000_000_123L);
        Assert.That(BurningLevelupPicked.Read(Reader(w)), Is.EqualTo(new BurningLevelupPicked(5_000_000_123L)));
        w = new ByteWriter(); w.WriteByte(0x0f); w.WriteLong(5_000_000_123L);
        Assert.That(BurningLevelupPicked.Read(Reader(w)), Is.Null, "another reward kind");
    }
}
