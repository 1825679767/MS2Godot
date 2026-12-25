// The EventReward send (SendOp::EventReward 0x97) as UICommunityDialog's OnVIPGMClick (client/ms2/uibuddyeventlistener.cpp,
// vfunc_28 @0x1418d3d70) writes it.
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>EventReward: u8 mode, u8 value. OnVIPGMClick sends mode 5, value 1; what the server does with it is
/// STILL-OPEN.</summary>
public sealed record EventRewardRequest(byte Mode, byte Value) : IOutPacket {
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Value); }
}

/// <summary>SendOp::EventReward from the event item box dialog's request button (UIItemEventOpenBoxDialog::SendEventReward
/// @0x140e48600, uiitemeventopenboxdialog.cpp:226): u8 2 and nothing else.</summary>
public sealed record EventRewardBoxRequest() : IOutPacket {
    public const byte Mode = 2;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>SendOp::EventReward from the stamp board's reward button (UIStampEventDialog::SendEventRewardMode0 @0x140ed8e60,
/// uistampeventdialog.cpp): u8 0, i32 the stamp count of the reward, u8 whether it is the special row. STILL-OPEN: the server's answer
/// is not handled by any recovered handler.</summary>
public sealed record StampRewardRequest(int Count, bool Special) : IOutPacket {
    public const byte Mode = 0;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(Count); w.WriteByte((byte)(Special ? 1 : 0)); }
}

/// <summary>SendOp::EventReward from the stamp board's complete reward button (SendEventRewardMode1 @0x140ed8f50): u8 1 and nothing else.</summary>
public sealed record StampCompleteRewardRequest() : IOutPacket {
    public const byte Mode = 1;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>SendOp::EventReward from the time run dialog's final reward button (UITimeRunEventDialog vfunc_28 "onClickFinalReward" @0x140ee2b30,
/// uitimeruneventdialog.cpp): u8 3 and nothing else; sent only while the event's final reward was not claimed (attend value 0x5dc). The server's
/// answer is the EventReward grant of mode 3.</summary>
public sealed record TimeRunFinalRewardRequest() : IOutPacket {
    public const byte Mode = 3;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>SendOp::EventReward from the time run dialog's distance reward ("onClickReward"): u8 4, i32 the reward's distance key; sent only for
/// the next unclaimed key (GetNextRewardKey of the claimed value 0x5dd). The server's answer is the EventReward grant of mode 4.</summary>
public sealed record TimeRunRewardRequest(int Key) : IOutPacket {
    public const byte Mode = 4;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(Key); }
}

/// <summary>SendOp::EventReward from the collect item group window's receive button (UICollectItemGroupEventDialog::OnReceive @0x140be8ba0,
/// uicollectitemgroupeventdialog.cpp): u8 0x13, i32 the event id; sent through SendPacketThrottled (key 0x13, 1000 ms) and only while every
/// condition item is held.</summary>
public sealed record CollectItemGroupRewardRequest(int EventId) : IOutPacket {
    public const byte Mode = 0x13;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(EventId); }
}

/// <summary>SendOp::EventReward from the burning event widget's reward button (UIBurningEventWidgetDialog vfunc_86 @0x140c5a930,
/// uileveluppackagewidgetdialog.cpp): u8 0x0f, i32 the event id.</summary>
public sealed record BurningLevelupRewardRequest(int EventId) : IOutPacket {
    public const byte Mode = 0x0f;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(EventId); }
}

/// <summary>SendOp::EventReward from the character list's burning level-up popup (UICharacterListDialog::SendEventReward @0x1418f00b0,
/// uicharacterlistdialog.cpp): on the box's first button, u8 0x10 and the i64 character id the box carries (Append&lt;__int64&gt;).</summary>
public sealed record BurningLevelupPickRequest(long CharacterId) : IOutPacket {
    public const byte Mode = 0x10;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteLong(CharacterId); }
}

/// <summary>RecvOp::EventReward on the character select (CSceneStateMulti::OnEventReward @0x141750050, scenestatemulti.cpp:850-858): u8 kind;
/// only kind 0x10 is read, then the character list's OnBurningLevelupRewardTaken (@0x1418ed6b0) reads an i64 character id. Null for any
/// other kind.</summary>
public sealed record BurningLevelupPicked(long CharacterId) {
    public static BurningLevelupPicked Read(ByteReader r) => r.ReadByte() == BurningLevelupPickRequest.Mode ? new(r.ReadLong()) : null;
}

/// <summary>RecvOp::EventReward as each running burning level-up event reads it (GameEventBurningLevelupCli::FUN_140ce7250 @0x140ce7250,
/// gameeventcli.cpp): u8 type; 0x0f (the reward taken) has no body, 0x11 (the jumping item) an i32 event id. Other types are not this
/// handler's; <see cref="Read"/> returns null for them.</summary>
public sealed record BurningLevelupReply(byte Type, int EventId) {
    public const byte RewardTaken = 0x0f, JumpingItem = 0x11;
    public static BurningLevelupReply Read(ByteReader r)
    {
        byte type = r.ReadByte();
        return type switch
        {
            RewardTaken => new(type, 0),
            JumpingItem => new(type, r.ReadInt()),
            _ => null,
        };
    }
}

/// <summary>RecvOp::EventReward (UIItemEventOpenBoxDialog::FUN_140e47f10 @0x140e47f10, :120-): u8 result; result 2 carries a bool
/// (false shows the failure notice) and closes the dialog. Other results are not read.</summary>
public sealed record EventRewardMessage(byte Result, bool Ok) {
    public static EventRewardMessage Read(ByteReader r)
    {
        byte result = r.ReadByte();
        return new(result, result == 2 && r.ReadBool());
    }
}

/// <summary>RecvOp::EventReward, the item-list modes of CSceneStateGame::OnEventReward (@0x141735dd0, scenestategame.cpp:9025): u8 mode.
/// Modes 0, 1 and 0x17: i32 count, then (i32 item id, u16 value) per entry. Modes 3 and 4: one (i32 item id, u16 value). Each pair is
/// the reward notice's FUN_141abf6e0(itemId, value). The stamp board (0, 1) refreshes after the notices and the time run event (3, 4)
/// opens its reward dialog; the long term attend modes (0x19-0x1b) carry no payload and are an empty grant. The gallery's modes
/// (UIGalleryEventDialog FUN_140c17200 @0x140c17200): 7 and 8 carry the u8 index of the card (<see cref="EventRewardGrant.Index"/>), 9 an item list like mode 0.
/// The snowman's modes (UISnowmanEventDialog FUN_140e96c50 @0x140e96c50) 12 and 13 are item lists like mode 0. Mode 2 is the item box (<see cref="EventRewardMessage"/>); <see cref="Read"/> returns null for it.</summary>
public sealed record EventRewardGrant(byte Mode, IReadOnlyList<(int ItemId, int Value)> Items, int Index = 0) {
    public static EventRewardGrant Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        var items = new List<(int, int)>();
        int index = 0;
        switch (mode)
        {
            case 0: case 1: case 9: case 12: case 13: case 0x17:
            {
                int count = r.ReadInt();
                for (int i = 0; i < count && i < 4096; i++) items.Add((ItemReader.Name(r.ReadInt()), (ushort)r.ReadShort()));
                break;
            }
            case 3: case 4:
                items.Add((ItemReader.Name(r.ReadInt()), (ushort)r.ReadShort()));
                break;
            case 7: case 8:                      // the gallery's card opened / card quest reward claimed: the card's index
                index = r.ReadByte();
                break;
            case 0x19: case 0x1a: case 0x1b:     // the long term attend dialog's modes: no payload is read (FUN_140c6bac0)
                break;
            default: return null;
        }
        return new EventRewardGrant(mode, items, index);
    }
}

/// <summary>SendOp::EventReward from the long term attend dialog's reward button (UILongTermAttendGiftDialog::SendEventRewardMode25,
/// uilongtermattendgiftdialog.cpp): u8 0x19, i32 the attended day of the reward; sent only for a day whose state is 1 (attended, not claimed).</summary>
public sealed record LongTermAttendRewardRequest(int Day) : IOutPacket {
    public const byte Mode = 0x19;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(Day); }
}

/// <summary>SendOp::EventReward from the long term attend dialog's attendance button (OnClickAttendance and SendEventRewardMode26):
/// u8 0x1a, u8 whether the missed day is bought with merat.</summary>
public sealed record LongTermAttendRequest(bool UseMerat) : IOutPacket {
    public const byte Mode = 0x1a;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte((byte)(UseMerat ? 1 : 0)); }
}

/// <summary>SendOp::EventReward from the long term attend dialog's game start call (SendEventRewardMode27): u8 0x1b and nothing else; the
/// server answers with the dialog's refresh (mode 0x1b).</summary>
public sealed record LongTermAttendSyncRequest() : IOutPacket {
    public const byte Mode = 0x1b;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>SendOp::EventReward from the gallery's card (UIGalleryEventDialog::SendEventRewardMode7, uigalleryeventdialog.cpp): u8 7, u8 the index of
/// the card; sent only while an event runs, fewer cards than the event's limit are opened (user value 0x640) and the index is a card.</summary>
public sealed record GalleryCardOpenRequest(byte Index) : IOutPacket {
    public const byte Mode = 7;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Index); }
}

/// <summary>SendOp::EventReward from the gallery's card quest reward button (SendEventRewardMode8): u8 8, u8 the index of the card.</summary>
public sealed record GalleryQuestRewardRequest(byte Index) : IOutPacket {
    public const byte Mode = 8;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Index); }
}

/// <summary>SendOp::EventReward from the gallery's board reward button (SendEventRewardMode9): u8 9 and nothing else; sent only once every card's
/// quest is rewarded and the board reward was not received (user value 0x641).</summary>
public sealed record GalleryBoardRewardRequest() : IOutPacket {
    public const byte Mode = 9;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>SendOp::EventReward from the snowman window's daily complete reward (UISnowmanEventDialog::SendEventRewardMode12 @0x140e95be0,
/// uisnowmaneventdialog.cpp:350): u8 12, u8 the index of the snowman; sent only for an index of the running event.</summary>
public sealed record SnowmanDailyRewardRequest(byte Index) : IOutPacket {
    public const byte Mode = 12;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Index); }
}

/// <summary>SendOp::EventReward from the snowman window's accumulated complete reward (SendEventRewardMode13 @0x140e95d90, :367): u8 13, u8 the
/// index of the snowman.</summary>
public sealed record SnowmanAccumRewardRequest(byte Index) : IOutPacket {
    public const byte Mode = 13;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Index); }
}

/// <summary>SendOp::EventReward from the bingo window's opening (UIBingoEventDialog vfunc_65 @0x140bad460, uibingoeventdialog.cpp): u8 0x14 and
/// nothing else; the server answers with <see cref="BingoStateMessage"/> of mode 0x14.</summary>
public sealed record BingoOpenRequest() : IOutPacket {
    public const byte Mode = 0x14;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>SendOp::EventReward from the bingo window's confirmed number (UIBingoEventDialog::OnMessage @0x140baf990): u8 0x16, i32 the item that
/// marks it (the free item in the normal state, the cash item in the rare one) and i32 the number on the board.</summary>
public sealed record BingoCheckRequest(int ItemId, int Number) : IOutPacket {
    public const byte Mode = 0x16;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(ItemId); w.WriteInt(Number); }
}

/// <summary>SendOp::EventReward from a reward's receive button (UIBingoEventDialog::SendEventRewardMode23 @0x140bb0e20): u8 0x17, i32 the index of
/// the reward (0 to 7). The server answers with the item list of <see cref="EventRewardGrant"/> mode 0x17.</summary>
public sealed record BingoRewardRequest(int Index) : IOutPacket {
    public const byte Mode = 0x17;
    public Outbound Op => Outbound.EventReward;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(Index); }
}

/// <summary>RecvOp::EventReward, the bingo window's modes (UIBingoEventDialog vfunc_79 @0x140baf3a0, uibingoeventdialog.cpp). Mode 0x14: i32 stage (the
/// seed of the board's shuffle), unicode comma list of the checked numbers, unicode comma list of the received reward indexes, i32 count and that many
/// i32 numbers called today. Mode 0x15 (a check or a reward went through): the two comma lists. <see cref="Read"/> returns null for other modes.</summary>
public sealed record BingoStateMessage(byte Mode, int Stage, string Checked, string Received, IReadOnlyList<int> Called) {
    public const byte Open = 0x14, Update = 0x15;
    public static BingoStateMessage Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        switch (mode)
        {
            case Open:
            {
                int stage = r.ReadInt();
                string chk = r.ReadUnicodeString(), rec = r.ReadUnicodeString();
                int n = r.ReadInt();
                var called = new List<int>(n > 0 && n < 4096 ? n : 0);
                for (int i = 0; i < n && i < 4096; i++) called.Add(r.ReadInt());
                return new BingoStateMessage(mode, stage, chk, rec, called);
            }
            case Update:
            {
                string chk = r.ReadUnicodeString(), rec = r.ReadUnicodeString();
                return new BingoStateMessage(mode, 0, chk, rec, Array.Empty<int>());
            }
            default: return null;
        }
    }
}
