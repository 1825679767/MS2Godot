using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

// The outbound packets of UIDungeonRoomInfo (uidungeonroomdialog.cpp): SendOp::RoomDungeon (0x2B on GMS2) with the modes the room
// panel sends, and the two party search modes of its search button. FUN_140710590 sends each one.

/// <summary>The mode byte of RoomDungeon in the client's data set. The global client has one mode of its own, 9 (the expense reward,
/// GMS2 @0x140846d70), so every KMS mode from 9 on is one higher there; 1 to 8 are the same.</summary>
public static class RoomDungeonModes {
    public static byte ToWire(byte mode, ProtocolProfile profile) => profile != null && profile.IsGms2 && mode >= 9 ? (byte) (mode + 1) : mode;
}

/// <summary>UIDungeonRoomInfo::RequestEntry @0x1412b6250 (uidungeonroomdialog.cpp:1702): RoomDungeon u8 2, u32 room id, bool party,
/// u32 portal id (m_pOwner->GetPortalId), bool use ticket.</summary>
public sealed record RoomDungeonEntryRequest(uint RoomId, bool Party, uint PortalId, bool UseTicket) : IOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) { w.WriteByte(2); w.WriteInt((int) RoomId); w.WriteBool(Party); w.WriteInt((int) PortalId); w.WriteBool(UseTicket); }
}

/// <summary>UIDungeonRoomInfo::OnUseExtraRewardItem @0x1412b5410 (:1497), the yes of the extra reward box: RoomDungeon u8 8, u32 room id. The
/// global version (GMS2 uidungeonroomdialog.cpp:1553-1575) also writes i64 the uid of the coupon item its check box chose, 0 with the box
/// unchecked or no coupon.</summary>
public sealed record RoomDungeonUseExtraRewardRequest(uint RoomId, long CouponUid = 0) : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) { w.WriteByte(8); w.WriteInt((int) RoomId); }
    public void Write(ByteWriter w, ProtocolProfile profile) { Write(w); if (profile.IsGms2) w.WriteLong(CouponUid); }
}

/// <summary>UIDungeonRoomInfo::RequestFindHelper @0x1412b5610 (:1556): RoomDungeon u8 0xf, u32 room id.</summary>
public sealed record RoomDungeonFindHelperRequest(uint RoomId) : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(RoomDungeonModes.ToWire(0xf, profile)); w.WriteInt((int) RoomId); }
}

/// <summary>UIDungeonRoomInfo::RequestFindMember @0x1412b5680 (:1566): RoomDungeon u8 0x10, u32 room id.</summary>
public sealed record RoomDungeonFindMemberRequest(uint RoomId) : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(RoomDungeonModes.ToWire(0x10, profile)); w.WriteInt((int) RoomId); }
}

/// <summary>UIDungeonRoomInfo::RequestChangeExpert @0x1412b56f0 (:1576): RoomDungeon u8 0x11, u32 room id.</summary>
public sealed record RoomDungeonChangeExpertRequest(uint RoomId) : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(RoomDungeonModes.ToWire(0x11, profile)); w.WriteInt((int) RoomId); }
}

/// <summary>UIDungeonRoomInfo::RequestLeaveDungeon @0x1412b5760 (:1586): RoomDungeon u8 1.</summary>
public sealed record RoomDungeonLeaveRequest : IOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => w.WriteByte(1);
}

/// <summary>UIDungeonRoomInfo::OnFavoriteMark @0x1412b5320 (:1482): RoomDungeon u8 0x18, u32 room id, bool selected.</summary>
public sealed record RoomDungeonFavoriteRequest(uint RoomId, bool Selected) : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(RoomDungeonModes.ToWire(0x18, profile)); w.WriteInt((int) RoomId); w.WriteBool(Selected); }
}

/// <summary>UIDungeonRoomInfo::OnPartySearch @0x1412b4330 (:1320), the search button not selected: Party u8 0x21, u32 room id.</summary>
public sealed record PartyDungeonSearchStartRequest(uint RoomId) : IOutPacket {
    public Outbound Op => Outbound.Party;
    public void Write(ByteWriter w) { w.WriteByte(0x21); w.WriteInt((int) RoomId); }
}

/// <summary>UIDungeonRoomInfo::OnPartySearch (:1335), the search button selected: Party u8 0x22, u8 Unk_ClubBuffTypeOf(group type).</summary>
public sealed record PartyDungeonSearchCancelRequest(byte ClubBuffType) : IOutPacket {
    public Outbound Op => Outbound.Party;
    public void Write(ByteWriter w) { w.WriteByte(0x22); w.WriteByte(ClubBuffType); }
}

// The outbound packets of UIDungeonControlCenter (uidungeoncategory.cpp); FUN_140710590 sends each one.

/// <summary>UIDungeonControlCenter::SendPartyMode32 @0x140c0cc30 (uidungeoncategory.cpp:603), the find button's match: Party u8 0x20, u8 1,
/// the bookmarked room ids as i32 count then u32 each (the set's order), bool false. The search dialog's page
/// (UIDungeonSearchPage::SendPartyMode32 @0x140e196e0, uidungeonsearchdialog.cpp:450) sends the same body with its own room set and
/// <paramref name="Start"/> true for the find button, false for the no-more-reward box's yes.</summary>
public sealed record PartyDungeonMatchRequest(IReadOnlyCollection<uint> RoomIds, bool Start = false) : IOutPacket {
    public Outbound Op => Outbound.Party;
    public void Write(ByteWriter w)
    {
        w.WriteByte(0x20); w.WriteByte(1);
        w.WriteInt(RoomIds.Count);
        foreach (uint id in RoomIds) w.WriteInt((int) id);
        w.WriteBool(Start);
    }
}

/// <summary>UIDungeonControlCenter::SendPartyMode34 @0x140c0ccc0 (uidungeoncategory.cpp:615), the find button's cancel: Party u8 0x22, u8 1.</summary>
public sealed record PartyDungeonMatchCancelRequest : IOutPacket {
    public Outbound Op => Outbound.Party;
    public void Write(ByteWriter w) { w.WriteByte(0x22); w.WriteByte(1); }
}

/// <summary>UIDungeonControlCenter::SendRoomDungeon @0x140c0ce20 (uidungeoncategory.cpp:668), a lobby's enter button: RoomDungeon u8 lobby
/// (DungeonControlCenterController.LobbyOfGroup in Ms2.Ui).</summary>
public sealed record RoomDungeonLobbyRequest(byte Lobby) : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) => w.WriteByte(RoomDungeonModes.ToWire(Lobby, profile));
}

/// <summary>CQuestManager::FUN_1416cf980(quest, 0) @0x1416cf980 (questmanager_2.cpp:1500), the quest window's party find: Party u8 0x20,
/// u8 Unk_ClubBuffTypeOf(room group type), i32 1, i32 room id, bool false. The body is the dungeon finder's
/// <see cref="PartyDungeonMatchRequest"/> with one room.
/// STILL-OPEN (GMS2): the layout is the KMS client's. No GMS2 exe counterpart is cited yet; the upstream server names Party 0x20
/// Unknown and has no handler, so the GMS2 leg sends the KMS bytes unchecked.</summary>
public sealed record PartyDungeonQuestFindRequest(byte ClubBuffType, int RoomId) : IOutPacket {
    public Outbound Op => Outbound.Party;
    public void Write(ByteWriter w) { w.WriteByte(0x20); w.WriteByte(ClubBuffType); w.WriteInt(1); w.WriteInt(RoomId); w.WriteBool(false); }
}

/// <summary>UIDungeonSearchUnitedReward's reset confirm, the yes of the box (FUN_140e14400, uidungeonhelper.cpp:291 @0x140e144b0, feature 0xb9
/// only): RoomDungeon u8 0x15. The server answers with RoomDungeon 0x17 (reset done).</summary>
public sealed record RoomDungeonUnitedRewardResetRequest : IProfileOutPacket {
    public Outbound Op => Outbound.RoomDungeon;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) => w.WriteByte(RoomDungeonModes.ToWire(0x15, profile));
}
